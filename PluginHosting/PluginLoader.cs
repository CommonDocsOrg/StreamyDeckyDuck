using System.Reflection;
using System.Runtime.Loader;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.PluginHosting;

/// <summary>Loads a plugin's DLL with its own copies of any libraries it brings along.</summary>
internal sealed class PluginLoader(string dll) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(dll))
{
    private readonly AssemblyDependencyResolver resolver = new(dll);
    private Type? type;

    public DeckPlugin Create()
    {
        if (type is null)
        {
            var found = LoadFromAssemblyPath(dll).GetExportedTypes()
                .Where(t => t.IsSubclassOf(typeof(DeckPlugin)) && !t.IsAbstract).ToList();
            type = found.Count == 1
                ? found[0]
                : throw new InvalidOperationException($"the DLL must have one public DeckPlugin class, but it has {found.Count}");
        }

        return (DeckPlugin)Activator.CreateInstance(type)!;
    }

    protected override Assembly? Load(AssemblyName name)
    {
        // The contract must be the app's own copy, or the types would not match.
        var path = name.Name == typeof(DeckPlugin).Assembly.GetName().Name ? null : resolver.ResolveAssemblyToPath(name);
        return path is null ? null : LoadFromAssemblyPath(path);
    }
}
