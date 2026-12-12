using System.Reflection;

var steamRoot = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    "Steam",
    "steamapps",
    "common",
    "Hollow Knight Silksong");
var steamApi = Path.Combine(
    steamRoot,
    "Hollow Knight Silksong_Data",
    "Plugins",
    "x86_64",
    "steam_api64.dll");

if (!File.Exists(steamApi))
{
    Console.Error.WriteLine($"steam_api64.dll not found: {steamApi}");
    return 2;
}

Environment.SetEnvironmentVariable("SteamAppId", "1030300");
File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "steam_appid.txt"), "1030300");
var steamworksAssembly = Assembly.LoadFrom(
    Path.Combine(AppContext.BaseDirectory, "com.rlabrecque.steamworks.net.dll"));

return ProbeRunner.Run(steamworksAssembly, steamApi);
