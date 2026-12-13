namespace Sinew.Engine;

/// <summary>A scope of names. Lookups walk out to the parent scopes.</summary>
public sealed class Environment
{
    private readonly Dictionary<string, Value> _values = new(StringComparer.Ordinal);

    public Environment(Environment? parent = null)
    {
        Parent = parent;
    }

    public Environment? Parent { get; }

    public bool TryGet(string name, out Value value)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._values.TryGetValue(name, out var found))
            {
                value = found;
                return true;
            }
        }

        value = NothingValue.Instance;
        return false;
    }

    public bool ContainsLocal(string name) => _values.ContainsKey(name);

    public void Define(string name, Value value) => _values[name] = value;

    public IEnumerable<string> LocalNames => _values.Keys;

    public IEnumerable<string> AllNames()
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            foreach (string name in scope._values.Keys)
            {
                yield return name;
            }
        }
    }
}
