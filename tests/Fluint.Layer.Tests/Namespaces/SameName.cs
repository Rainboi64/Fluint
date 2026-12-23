// Two different module interfaces that share the simple name "IWidget". The old loader compared Type.Name
// only, so it could not tell them apart.

namespace Fluint.Layer.Tests.Alpha
{
    [Initialization(InitializationMethod.Transient)]
    public interface IWidget : IModule
    {
    }

    public sealed class Widget : IWidget
    {
    }
}

namespace Fluint.Layer.Tests.Beta
{
    [Initialization(InitializationMethod.Transient)]
    public interface IWidget : IModule
    {
    }

    public sealed class Widget : IWidget
    {
    }
}
