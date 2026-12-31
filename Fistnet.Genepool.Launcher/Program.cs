using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Fistnet.Genepool.Launcher;

/// <summary>Starts the viewer: the local Godot program with the project folder Fistnet.Genepool.Godot.</summary>
internal static class Program
{
    private const string GodotProgram = "Godot_v4.8-stable_mono_win64.exe";
    private const string GodotDownload =
        "https://github.com/godotengine/godot-builds/releases/download/4.8-stable/Godot_v4.8-stable_mono_win64.zip";
    private const string BuildCommand = "dotnet build Fistnet.Genepool.slnx -c Debug";
    private const uint ErrorIcon = 0x10;

    // Both entry points in the repository are refreshed from the same build.
#if DEBUG
    private static readonly bool lastBuildWasDebug = true;
#else
    private static readonly bool lastBuildWasDebug = false;
#endif

    // With --wait: stay until Godot ends, return its exit code, and never open a message box.
    private static bool wait;

    private static int Main(string[] args)
    {
        wait = args.Length > 0 && args[0] == "--wait";
        if (wait) args = args[1..];
        // The file-management CLI never starts Godot or opens a desktop dialog.
        bool observatory = args.Length > 0 && args[0] == "--observatory";
        if (observatory) wait = true;
        try
        {
            return observatory ? Observatory.Command(FindRepository(), args[1..]) : Launch(args);
        }
        catch (Exception ex)
        {
            return Fail((observatory ? "Observatory: " : "Genepool could not be started.\n\n") + ex.Message);
        }
    }

    private static int Launch(string[] godotArguments)
    {
        string? root = FindRepository();
        if (root == null)
            return Fail("The Genepool repository was not found.\n\n" +
                "Keep the launcher and its build files inside the repository. For the desktop, make a shortcut to Genepool.exe.");

        string viewer = Path.Combine(root, "Fistnet.Genepool.Godot");
        string godotFolder = Path.Combine(root, ".tools", "godot", "4.8");
        string godot = Path.Combine(godotFolder, GodotProgram);
        if (!File.Exists(godot))
            return Fail($"Godot 4.8 .NET is missing.\n\nDownload:\n{GodotDownload}\n\n" +
                $"Unpack it so that {GodotProgram} and the folder GodotSharp are directly in:\n{godotFolder}");

        // Godot always loads the Debug build of the viewer. After a Release build that one may be older than the code.
        if (!lastBuildWasDebug)
            return Fail("The last build was a Release build, but Godot loads the Debug build of the viewer, which may be older. " +
                $"Build the solution in Debug:\n\n{BuildCommand}");
        string viewerDll = Path.Combine(viewer, ".godot", "mono", "temp", "bin", "Debug", "Fistnet.Genepool.Godot.dll");
        if (!File.Exists(viewerDll))
            return Fail($"The viewer is not built yet. Build the solution in Debug first:\n\n" +
                $"{BuildCommand}\n\nMissing file:\n{viewerDll}");

        // This empty file makes Godot keep its editor settings in its own folder.
        string portableMarker = Path.Combine(godotFolder, "._sc_");
        if (!File.Exists(portableMarker)) File.Create(portableMarker).Dispose();

        var start = new ProcessStartInfo(godot) { UseShellExecute = false, WorkingDirectory = viewer };
        foreach (string argument in new[] { "--path", viewer, "--rendering-method", "gl_compatibility" }.Concat(godotArguments))
            start.ArgumentList.Add(argument);
        SetEnvironment(start.Environment, root);
        // Dense seasons produce many short-lived candidates. Ask .NET to collect them in
        // parallel in the player only. Leave the editor and explicit runtime choices alone.
        bool player = !godotArguments.Any(arg => arg is "--editor" or "-e" or "--project-manager" or "-p");
        Observatory.ConfigureChild(start.Environment, root, player);
        if (player && !start.Environment.ContainsKey("DOTNET_gcServer") && !start.Environment.ContainsKey("COMPlus_gcServer"))
            start.Environment["DOTNET_gcServer"] = "1";

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Godot did not start.");
        if (wait)
        {
            process.WaitForExit();
            return process.ExitCode;
        }
        // Long enough to notice a failed start.
        if (process.WaitForExit(5000) && process.ExitCode != 0)
            return Fail($"Godot ended right after the start with exit code {process.ExitCode}.");
        return 0;
    }

    private static string? FindRepository()
    {
        // With `dotnet bin\Genepool.dll` the process is dotnet.exe, not our launcher.
        // Start beside the managed entry point, never in the caller's working directory.
        string? folder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder, "Fistnet.Genepool.Godot", "project.godot")))
            folder = Path.GetDirectoryName(folder);
        return folder;
    }

    /// <summary>Keeps the data of Godot and .NET inside the repository. tools/Setup.ps1 writes the same values for Visual Studio.</summary>
    private static void SetEnvironment(IDictionary<string, string?> environment, string root)
    {
        string data = Path.Combine(root, ".tools", "godot-process");
        string temporary = Path.Combine(data, "tmp");
        environment["APPDATA"] = Path.Combine(data, "roaming");
        environment["LOCALAPPDATA"] = Path.Combine(data, "local");
        environment["TEMP"] = temporary;
        environment["TMP"] = temporary;
        environment["DOTNET_CLI_HOME"] = Path.Combine(data, "dotnet");
        foreach (string name in new[] { "APPDATA", "LOCALAPPDATA", "TEMP", "DOTNET_CLI_HOME" })
            Directory.CreateDirectory(environment[name]!);

        environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        environment["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false";
        environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false";
        environment["NUGET_PACKAGES"] = Path.Combine(root, ".tools", "nuget", "packages");
    }

    private static int Fail(string message)
    {
        if (wait) Console.Error.WriteLine(message);
        else MessageBoxW(0, message, "Genepool", ErrorIcon);
        return 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
}
