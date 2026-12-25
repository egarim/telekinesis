namespace Telekinesis.Abstractions;

/// <summary>
/// A backend whose application ids are not process ids (AT-SPI uses bus addresses) but which can tell the process.
/// Discovery of an application's own files, such as its Medium manifest, needs the process.
/// </summary>
public interface IApplicationProcessBackend
{
    /// <summary>The process that owns the application, or null when it is gone or unknown.</summary>
    Task<int?> GetProcessIdAsync(string applicationId, CancellationToken ct = default);
}
