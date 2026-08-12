namespace Cutout.Providers;

/// <summary>
/// Where the optional sensor service stands.
///
/// Only ring0 readings depend on it — CPU package temperature, motherboard fan RPM and
/// duty, voltages. Everything else the app shows works without it, without a driver and
/// without elevation, which is why none of these states is an error. Most installs will
/// sit at <see cref="NotInstalled"/> forever and be entirely healthy.
/// </summary>
public enum SensorServiceState
{
    /// <summary>Nothing has been attempted yet.</summary>
    Unknown,

    /// <summary>Connected and answering. Ring0 sensors are available.</summary>
    Answering,

    /// <summary>The service control manager says there is no such service. The normal case.</summary>
    NotInstalled,

    /// <summary>Installed, but this account was refused permission to start it.</summary>
    NotPermitted,

    /// <summary>
    /// Installed as far as anyone can tell, and not responding. A crash, a stopped service
    /// that will not start, or something squatting the pipe name.
    /// </summary>
    NotAnswering
}
