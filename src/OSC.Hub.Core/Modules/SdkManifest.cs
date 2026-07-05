namespace OSC.Hub.Core.Modules;

public sealed record SdkPackageManifest(
    string Kind,
    string PackageId,
    string Version,
    string MinHostVersion,
    string AssemblyFile,
    string Sha256,
    string Publisher);

public sealed record SdkInstalledManifest(
    string PackageId,
    string Version,
    string Sha256,
    string AssemblyFile,
    DateTime AppliedAtUtc);

public sealed record SdkPendingUpdate(
    string PackageId,
    string Version,
    string Sha256,
    string AssemblyFile,
    DateTime DownloadedAtUtc);
