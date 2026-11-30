namespace Sunmeat.Nexus;

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class NexusGetAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}
