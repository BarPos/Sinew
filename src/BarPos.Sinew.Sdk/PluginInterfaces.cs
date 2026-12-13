namespace BarPos.Sinew.Sdk;

// These interfaces mark the plugin surface planned for milestone 5. Their members will grow
// when tables (milestone 2) and renderers (milestone 3) exist; plugins should not ship against
// them before the first public release.

/// <summary>A Sinew plugin: a .NET assembly that registers readers, functions and renderers.</summary>
public interface ISinewPlugin
{
    /// <summary>The name used in <c>use</c> statements, such as <c>pdf_export</c>.</summary>
    string Name { get; }

    /// <summary>Called once when the plugin is loaded.</summary>
    void Register(IPluginRegistry registry);
}

/// <summary>Where a plugin registers what it provides.</summary>
public interface IPluginRegistry
{
    /// <summary>Adds a reader for a new data source.</summary>
    void AddReader(IReader reader);

    /// <summary>Adds a function callable from Sinew code.</summary>
    void AddFunction(IFunction function);

    /// <summary>Adds an output format.</summary>
    void AddRenderer(IRenderer renderer);
}

/// <summary>Reads a data source into a table, such as <c>read pdf</c>.</summary>
public interface IReader
{
    /// <summary>The word after <c>read</c>, such as <c>csv</c> or <c>xlsx</c>.</summary>
    string Format { get; }
}

/// <summary>A function callable from Sinew code.</summary>
public interface IFunction
{
    /// <summary>The name Sinew code calls it by.</summary>
    string Name { get; }

    /// <summary>Parameter names; a trailing '?' marks an optional one.</summary>
    IReadOnlyList<string> Parameters { get; }
}

/// <summary>Writes a value to an output format, such as PDF.</summary>
public interface IRenderer
{
    /// <summary>The file extension this renderer handles, without the dot.</summary>
    string Extension { get; }
}

/// <summary>Information about the SDK a plugin was built against.</summary>
public static class SdkInfo
{
    /// <summary>The SDK contract version. A plugin built for a newer contract is refused.</summary>
    public const int ContractVersion = 1;
}
