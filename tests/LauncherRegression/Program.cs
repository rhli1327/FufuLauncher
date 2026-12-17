using System.IO.Compression;
using System.Security.Cryptography;
using FufuLauncher.Constants;
using FufuLauncher.Helpers;
using FufuLauncher.Services;

// All fixtures live in this test executable's output, never in the application output.
bool isLiteDownload = args.Length == 2 && args[0] == "--downloaded-lite";
string pluginFileName = isLiteDownload ? "YuanShen-UnlockerLite.dll" : "FufuLauncher.UnlockerIsland.dll";
string pluginRelativePath = Path.Combine("Plugins", isLiteDownload ? "YuanShen-UnlockerLite" : "FuFuPlugin", pluginFileName);
string manifestRelativePath = Path.Combine("Assets", "Launcher", "hash.txt");
string pluginPath = Path.Combine(AppContext.BaseDirectory, pluginRelativePath);
string manifestPath = Path.Combine(AppContext.BaseDirectory, manifestRelativePath);
Directory.CreateDirectory(Path.GetDirectoryName(pluginPath)!);
Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);

if (args.Length == 2 && args[0] == "--packaged")
{
    // Exercise the native core and final integrity manifest produced by the release build.
    string packagedDirectory = Path.GetFullPath(args[1]);
    foreach (string relativePath in new[] { "Launcher.dll", pluginRelativePath, manifestRelativePath })
        File.Copy(Path.Combine(packagedDirectory, relativePath), Path.Combine(AppContext.BaseDirectory, relativePath), true);
}
else if (args.Length == 2 && (args[0] == "--downloaded" || isLiteDownload))
{
    // Work on a copy: the production verifier deletes files with invalid hashes.
    string bundlePath = Path.Combine(AppContext.BaseDirectory, "downloaded-plugin.zip");
    File.Copy(Path.GetFullPath(args[1]), bundlePath, true);
    PluginVerifier.VerifyFileHash(bundlePath, isLiteDownload ? ApiEndpoints.LitePluginSha256 : ApiEndpoints.PluginSha256, "Downloaded plugin bundle");
    using var bundle = ZipFile.OpenRead(bundlePath);
    var entry = bundle.GetEntry(pluginFileName)
        ?? throw new InvalidDataException("Downloaded bundle has no main plugin");
    entry.ExtractToFile(pluginPath, true);
    PluginVerifier.VerifyFileHash(pluginPath, isLiteDownload ? ApiEndpoints.LitePluginDllSha256 : ApiEndpoints.PluginDllSha256, "Downloaded plugin DLL");
    // A separately built download must also work with a different installed manifest.
    File.WriteAllLines(manifestPath, ["", "", "", new string('0', 128)]);
}
else if (args.Length == 0)
{
    File.WriteAllText(pluginPath, "Reviewed plugin fixture");
    File.WriteAllLines(manifestPath, ["", "", "", Convert.ToHexString(SHA512.HashData(File.ReadAllBytes(pluginPath)))]);
}
else
{
    throw new ArgumentException("Usage: LauncherRegression [--packaged <application output> | --downloaded <plugin ZIP> | --downloaded-lite <Lite plugin ZIP>]");
}

int passed = 0;
void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException($"FAIL: {description}");
    Console.WriteLine($"PASS: {description}");
    passed++;
}

var launcher = new LauncherService();
if (args.Length != 0 && args[0] == "--packaged")
    Check(LauncherService.IsLauncherDllLoaded, "Windows can load the packaged native launcher with its final manifest");

string ResolveVerifiedPath() => PluginInjectionResolver.ResolvePrimaryDllPath(
    Path.Combine(AppContext.BaseDirectory, "Plugins"), isLiteDownload,
    path => LauncherService.IsAllowedPluginDllPath(path));

string resolvedPath = ResolveVerifiedPath();
Check(resolvedPath == (isLiteDownload ? LauncherService.GetBundledLitePluginDllPath() : launcher.GetDefaultDllPath()),
    "Primary plugin selection agrees with the launcher's allowlisted paths");
Check(resolvedPath == pluginPath, "Elevated launch resolves the bundled plugin without the native default-path export");
Check(LauncherService.IsAllowedPluginDllPath(resolvedPath), args.Length != 0 && (args[0] == "--downloaded" || isLiteDownload)
    ? "Elevated launch accepts the verified download even with a different installed manifest"
    : "Elevated launch accepts the packaged plugin and manifest");
Check(!LauncherService.IsAllowedPluginDllPath(""), "Empty plugin paths remain rejected");

bool missingHashRejected = false;
try { PluginVerifier.VerifyFileHash(pluginPath, "", "Plugin without a build pin"); }
catch (HashMismatchException) { missingHashRejected = true; }
Check(missingHashRejected && File.Exists(pluginPath), "Missing plugin build pins fail closed without deleting installed files");

missingHashRejected = false;
try { PluginVerifier.VerifyLuaHash("return true", ""); }
catch (HashMismatchException) { missingHashRejected = true; }
Check(missingHashRejected, "Lua scripts without a hash remain rejected");

string outsidePath = Path.Combine(AppContext.BaseDirectory, "outside.dll");
byte[] originalPlugin = File.ReadAllBytes(pluginPath);
byte[] originalManifest = File.ReadAllBytes(manifestPath);
try
{
    File.Copy(pluginPath, outsidePath, true);
    Check(!LauncherService.IsAllowedPluginDllPath(outsidePath), "Identical bytes outside the allowed plugin path remain rejected");

    File.AppendAllText(pluginPath, "tampered");
    Check(string.IsNullOrEmpty(ResolveVerifiedPath()), "A modified plugin at the correct path remains rejected");

    File.WriteAllText(pluginPath, "Untrusted replacement plugin");
    File.WriteAllLines(manifestPath, ["", "", "", new string('0', 128)]);
    Check(!LauncherService.IsAllowedPluginDllPath(resolvedPath), "An untrusted plugin hash remains rejected");

    if (isLiteDownload)
    {
        File.WriteAllLines(manifestPath, ["", "", "", Convert.ToHexString(SHA512.HashData(File.ReadAllBytes(pluginPath)))]);
        Check(!LauncherService.IsAllowedPluginDllPath(resolvedPath), "A forged local manifest cannot override the pinned Lite plugin hash");
    }

    File.Delete(pluginPath);
    Check(!LauncherService.IsAllowedPluginDllPath(resolvedPath), "A missing plugin remains rejected");
}
finally
{
    File.WriteAllBytes(pluginPath, originalPlugin);
    File.WriteAllBytes(manifestPath, originalManifest);
    File.Delete(outsidePath);
}

Console.WriteLine($"{passed} launcher regression checks passed.");
