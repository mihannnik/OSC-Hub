using System.Security.Cryptography;
using System.Text.Json;
using OSC.Hub.Core.Modules;

if (args.Length >= 3 && args[0] == "pack")
{
    var sourceDir = Path.GetFullPath(args[1]);
    var outputPath = Path.GetFullPath(args[2]);
    if (!Directory.Exists(sourceDir))
    {
        Console.Error.WriteLine("Source directory not found: " + sourceDir);
        return 1;
    }

    HubModulePackage.WriteFromDirectory(sourceDir, outputPath);

    var keyPath = GetArg(args, "--key");
    if (keyPath is not null)
    {
        if (!File.Exists(keyPath))
        {
            Console.Error.WriteLine("Signing key not found: " + keyPath);
            return 1;
        }

        var pem = await File.ReadAllTextAsync(keyPath);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        HubModulePackageSignature.SignFile(outputPath, rsa);
        Console.WriteLine("Signed package: " + outputPath);
    }

    Console.WriteLine("Packed: " + outputPath);
    return 0;
}

if (args.Length >= 2 && args[0] == "loadtest")
{
    var path = Path.GetFullPath(args[1]);
    var alc = new System.Runtime.Loader.AssemblyLoadContext("test", true);
    try
    {
        var asm = alc.LoadFromAssemblyPath(path);
        Console.WriteLine("Loaded: " + asm.FullName);
        foreach (var t in asm.GetTypes())
        {
            if (t.IsAbstract || t.IsInterface) continue;
            if (t.GetInterfaces().Any(i => i.Name == "IHubModule"))
                Console.WriteLine("Module: " + t.FullName);
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAIL: " + ex);
        return 1;
    }
    return 0;
}

if (args.Length >= 2 && args[0] == "genkey")
{
    var privatePath = args[1];
    var publicPath = args.Length > 2 ? args[2] : Path.ChangeExtension(privatePath, ".pub.pem");
    var rsa = RSA.Create(2048);
    File.WriteAllText(privatePath, rsa.ExportRSAPrivateKeyPem());
    File.WriteAllText(publicPath, rsa.ExportRSAPublicKeyPem());
    Console.WriteLine($"Keys: {privatePath}, {publicPath}");
    return 0;
}

if (args.Length >= 2 && args[0] == "sign-sdk")
{
    var dllPath = Path.GetFullPath(args[1]);
    if (!File.Exists(dllPath))
    {
        Console.Error.WriteLine("DLL not found: " + dllPath);
        return 1;
    }

    var version = GetArg(args, "--version") ?? "1.0.0";
    var minHostVersion = GetArg(args, "--min-host-version") ?? "1.0.0";
    var sha256 = ComputeSha256(dllPath);
    var manifest = new
    {
        kind = "sdk",
        packageId = "osc-hub-abstractions",
        version,
        minHostVersion,
        assemblyFile = Path.GetFileName(dllPath),
        sha256,
        publisher = "OSC Hub"
    };

    var manifestPath = Path.ChangeExtension(dllPath, ".manifest.json");
    var manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
    await File.WriteAllTextAsync(manifestPath, manifestJson);

    Console.WriteLine("Manifest: " + manifestPath);
    Console.WriteLine("SHA256: " + sha256);
    return 0;
}

if (args.Length >= 2 && args[0] == "sign")
{
    var dllPath = Path.GetFullPath(args[1]);
    if (!File.Exists(dllPath))
    {
        Console.Error.WriteLine("DLL not found: " + dllPath);
        return 1;
    }

    var moduleId = GetArg(args, "--module-id") ?? Path.GetFileNameWithoutExtension(dllPath).Replace("OSC.Hub.Module.", "").ToLowerInvariant();
    var displayName = GetArg(args, "--name") ?? moduleId;
    var version = GetArg(args, "--version") ?? "1.0.0";

    var sha256 = ComputeSha256(dllPath);
    var manifest = new
    {
        moduleId,
        displayName,
        assemblyFile = Path.GetFileName(dllPath),
        sha256,
        version,
        publisher = "OSC Hub"
    };

    var manifestPath = Path.ChangeExtension(dllPath, ".manifest.json");
    var manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
    await File.WriteAllTextAsync(manifestPath, manifestJson);

    Console.WriteLine("Manifest: " + manifestPath);
    Console.WriteLine("SHA256: " + sha256);
    return 0;
}

Console.WriteLine("Usage:");
Console.WriteLine("  OSC.Hub.SignTool sign <path-to.dll> [--module-id id] [--name display] [--version x.y.z]");
Console.WriteLine("  OSC.Hub.SignTool sign-sdk <path-to.dll> [--version x.y.z] [--min-host-version x.y.z]");
Console.WriteLine("  OSC.Hub.SignTool pack <source-dir> <output.hubmodule> [--key private.pem]");
return 1;

static string? GetArg(string[] args, string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static string ComputeSha256(string path)
{
    using var sha = System.Security.Cryptography.SHA256.Create();
    using var fs = File.OpenRead(path);
    return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
}
