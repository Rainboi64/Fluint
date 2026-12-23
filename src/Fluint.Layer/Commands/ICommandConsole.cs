namespace Fluint.Layer.Commands;

[Initialization(InitializationMethod.Scoped)]
public interface ICommandConsole : IModule
{
    (string command, string[] arguments) Parse(string input);
    void Execute(string command);
    void Listen();
}