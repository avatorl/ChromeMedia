// Tells Chrome which program to start for the extension, finds the extension's folder, and checks whether Chrome is open.
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace ChromeMedia.Core;

public static class ChromeSetup
{
    // The ID that Chrome works out from the "key" in extension\manifest.json. If the key changes, this must change too.
    public const string ExtensionId = "aocacejlfgocpgjhlfhilhbnikndkkmo";

    private const string RelayName = "chromemedia.relay";
    private const string RegistryKey = @"Software\Google\Chrome\NativeMessagingHosts\" + RelayName;

    // Registers the relay with Chrome for the current user. Does nothing if that is already right.
    // Returns a message for the user if it fails.
    // WARNING: writes one small file in the app's own settings folder and one registry entry. Both have fixed names that belong
    // to this app only, so nothing of another program can be overwritten.
    public static string? Register(string folder)
    {
        string relay = Path.Combine(AppContext.BaseDirectory, "ChromeMediaRelay.exe"), file = Path.Combine(folder, RelayName + ".json");
        if (!File.Exists(relay))
            return "A part of ChromeMedia is missing (ChromeMediaRelay.exe), so Chrome can't connect. Please install or build the app again.";
        try
        {
            string wanted = JsonSerializer.Serialize(new
            {
                name = RelayName,
                description = "Connects the ChromeMedia extension with the ChromeMedia app",
                path = relay,
                type = "stdio",
                allowed_origins = new[] { $"chrome-extension://{ExtensionId}/" },
            }, new JsonSerializerOptions { WriteIndented = true });
            if (!File.Exists(file) || File.ReadAllText(file) != wanted)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(file, wanted);
            }
            using var key = Registry.CurrentUser.CreateSubKey(RegistryKey);
            if (key.GetValue("") as string != file) key.SetValue("", file);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            return $"Windows did not allow connecting the app with Chrome. Your PC may be managed by an organization that blocks this. (Details: {e.Message})";
        }
    }

    // The folder to load in Chrome: next to the app, or higher up when the app runs from the project's build folder.
    public static string? ExtensionFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string candidate = Path.Combine(folder.FullName, "extension");
            if (File.Exists(Path.Combine(candidate, "manifest.json")) && File.Exists(Path.Combine(candidate, "background.js"))) return candidate;
        }
        return null;
    }

    // Whether any Chrome process is running, to tell "Chrome is closed" from "the extension is missing".
    public static bool ChromeIsRunning()
    {
        var found = Process.GetProcessesByName("chrome");
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    }
}
