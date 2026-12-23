using Fluint.Layer.Modularity;

namespace Fluint.TemplateModule;

/// <summary>
///     These run in a separate process before a new version is swapped in. A test that throws keeps the new
///     version out. The constructor can ask for modules, like any module class.
/// </summary>
public class TemplateCommandTests
{
    [ModuleTest]
    public void GreetsByName()
    {
        var result = new TemplateCommand().Run(new TemplateCommand.Arguments { Name = "Sam" });

        Check.Equal("Hello, Sam!", result.Message);
    }
}
