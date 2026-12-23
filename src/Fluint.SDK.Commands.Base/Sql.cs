//
// Sql.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Commands;
using Fluint.Layer.Storage;

namespace Fluint.SDK.Commands.Base;

// Read: SQLite itself refuses to change anything through this connection. Restricted: the tables hold
// things an agent has no business with by default (everything the user typed into the console, among
// others), and their layout is private to the storage library. The console always has the command; an
// agent gets it only when the allowlist names it.
[Command("sql", "Runs a read-only SQL query on the application database. Without a query it lists the tables. " +
                "A statement that would change the database fails.",
    Access = CommandAccess.Read, Restricted = true)]
public class Sql : Command<Sql.Arguments>
{
    /// <summary>
    ///     A console is for looking, not for exporting: past this many rows the output stops and says so.
    /// </summary>
    private const int MaxRows = 200;

    /// <summary>
    ///     Longer values are cut, so one large JSON value cannot push every other column off the screen.
    /// </summary>
    private const int MaxCellLength = 80;

    private const string ListTables =
        "SELECT name AS \"table\" FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";

    private readonly ModulePacket _packet;

    // The inspector is looked up when the command runs, not here. Every command is built in one go, so a
    // constructor that fails in a host without a database would take all the other commands down with it.
    public Sql(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        if (!_packet.IsRegistered(typeof(IStorageInspector)))
        {
            return CommandResult.Error("This program did not open an application database, so there is nothing to query.");
        }

        var inspector = _packet.Resolve<IStorageInspector>();

        var listing = string.IsNullOrWhiteSpace(arguments.Query);
        var result = inspector.Query(listing ? ListTables : arguments.Query, MaxRows);

        var text = listing
            ? $"{inspector.Path}\n\n{Format(result)}\nTry: sql select * from <table>"
            : Format(result);

        return CommandResult.Ok(
            new { columns = result.Columns, rows = result.Rows, truncated = result.Truncated },
            text);
    }

    public sealed class Arguments
    {
        // Rest: an SQL statement is full of spaces, and nobody wants to quote it on the console.
        [Parameter("One SQL statement that reads, such as SELECT. Left out: list the tables.", Rest = true)]
        public string Query
        {
            get;
            init;
        }
    }

    /// <summary>
    ///     Turns a result into the text shown in the console: a table, then a line with the row count.
    /// </summary>
    public static string Format(StorageQueryResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.Columns.Count == 0)
        {
            return "The statement returned no table.";
        }

        var table = new ConsoleTable(result.Columns.ToArray());
        foreach (var row in result.Rows)
        {
            table.AddRow(row.Select(FormatCell).ToArray<object>());
        }

        var count = result.Rows.Count == 1 ? "1 row" : $"{result.Rows.Count} rows";
        var more = result.Truncated ? " shown, there are more. Add LIMIT or WHERE to narrow it down." : "";

        return $"{table.ToMarkDownString()}{count}{more}";
    }

    private static string FormatCell(object value)
    {
        var text = value switch
        {
            null => "NULL",
            byte[] bytes => $"<blob, {bytes.Length} bytes>",
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };

        // A line break inside a cell would break the table apart.
        text = text.Replace("\r", "").Replace('\n', ' ').Replace('\t', ' ');

        return text.Length <= MaxCellLength ? text : text[..(MaxCellLength - 1)] + "…";
    }
}
