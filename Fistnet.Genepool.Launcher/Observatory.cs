#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using static Fistnet.Genepool.Launcher.ObservatoryFiles;

namespace Fistnet.Genepool.Launcher;

/// <summary>Installs the portable reader files and binds only this copy of the launcher.
/// No Godot, Control or other runtime dependency is needed for these commands.</summary>
internal static class Observatory
{
    private const string Format = "genepool-observatory";
    private const string Header = "genepool-observatory binding v1";
    private const string SetupHint = "Use --observatory setup <folder> with a new dedicated folder or a matching v1 store.";
    private const string Usage = "Usage: dotnet .\\bin\\Genepool.dll [--wait] --observatory setup <folder> | status | capture <viewerId> | off";
    private static readonly string[] Folders = ["runs", "pinned", "live"];
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private sealed record Binding(string Repository, string Folder, string StoreId);

    internal static int Command(string? root, string[] args)
    {
        if (root == null) throw new IOException("Keep the launcher in its Genepool repository.");
        string repository = LocalPath(root);
        switch (args)
        {
            case ["setup", var folder]:
                Setup(repository, LocalPath(folder));
                break;
            case ["off"]:
                if (ReadBinding(repository) != null) File.Delete(Config(repository));
                Console.WriteLine("Observatory off for future launches. Existing viewers and files are unchanged.");
                break;
            case ["status"]:
                if (Attached(repository) is { } store) Status(store);
                else Console.WriteLine("Observatory off. " + SetupHint);
                break;
            case ["capture", var id] when IsId(id):
                Request(Attached(repository) ?? throw new IOException("Observatory off. " + SetupHint), id);
                break;
            default:
                throw new ArgumentException(Usage + "\nFor capture, copy the 32 lowercase hex digits from status.");
        }
        return 0;
    }

    internal static void ConfigureChild(IDictionary<string, string?> environment, string repository, bool player)
    {
        const string rootKey = "GENEPOOL_OBSERVATORY_ROOT", idKey = "GENEPOOL_OBSERVATORY_ID";
        environment.Remove(rootKey);
        environment.Remove(idKey);
        if (!player) return;
        Binding? store;
        try { store = Attached(LocalPath(repository)); }
        catch (Exception ex)
        {
            // A moved repository or missing removable drive must not stop normal play.
            Console.Error.WriteLine($"Observatory disabled: {ex.Message} Run --observatory status for details.");
            return;
        }
        if (store == null) return;
        environment[rootKey] = store.Folder;
        environment[idKey] = store.StoreId;
    }

    private static string Config(string repository) => Path.Combine(repository, ".tools", "observatory.local");
    private static bool IsId(string? id) => Guid.TryParseExact(id, "N", out Guid value) && value.ToString("N") == id;

    // Private to .tools, never exported. Both paths are absolute: a copied or moved tree
    // must be reattached explicitly, not silently redirected to the previous workspace.
    private static Binding? ReadBinding(string repository)
    {
        string file = Config(repository);
        if (!FilePresent(file)) return null;
        string invalid = $"Unrecognized binding. Inspect and move aside {file} before setup or off.";
        string[] lines;
        try { lines = Utf8.GetString(Read(file)).Split("\r\n"); }
        catch (DecoderFallbackException ex) { throw new IOException(invalid, ex); }
        if (lines is [Header, var owner, var folder, var id] && IsId(id) &&
            Path.IsPathFullyQualified(owner) && Path.IsPathFullyQualified(folder))
            return new Binding(owner, folder, id);
        throw new IOException(invalid);
    }

    private static Binding? Attached(string repository)
    {
        Binding? binding = ReadBinding(repository);
        if (binding == null) return null;
        if (!string.Equals(binding.Repository, repository, StringComparison.OrdinalIgnoreCase))
            throw new IOException("This copy moved; its previous binding is inactive. " + SetupHint);
        string folder = LocalPath(binding.Folder);
        if (folder != binding.Folder || ValidateStore(folder) != binding.StoreId)
            throw new IOException("The Observatory folder no longer matches the binding. " + SetupHint);
        return binding;
    }

    private static void Setup(string repository, string folder)
    {
        string file = Config(repository);
        var previous = ReadBinding(repository); // Never overwrite unknown data.
        string tools = Path.GetDirectoryName(file)!;
        string templates = Path.Combine(repository, "Observatory");
        if (folder.Equals(tools, StringComparison.OrdinalIgnoreCase) ||
            (folder + "\\").StartsWith(file + "\\", StringComparison.OrdinalIgnoreCase) ||
            (folder + "\\").StartsWith(templates + "\\", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a separate folder outside the templates and launcher configuration.");

        bool existing = DirectoryPresent(folder);
        if (existing && !FilePresent(Path.Combine(folder, "index.json")))
            throw new IOException($"Folder already exists without an Observatory index: {folder}. {SetupHint}");
        string id = existing ? ValidateStore(folder) : Guid.NewGuid().ToString("N");
        var files = Templates(templates);
        if (existing)
        {
            foreach (var (name, bytes) in files)
                if (name != "policy.json" && !Read(Path.Combine(folder, name), 262144).AsSpan().SequenceEqual(bytes))
                    throw new IOException($"Different v1 guide or schema: {name}. Nothing overwritten. {SetupHint}");
        }
        byte[] binding = Utf8.GetBytes(string.Join("\r\n", Header, repository, folder, id));
        if (binding.Length > 65536) throw new IOException("Choose a shorter Observatory path.");
        DirectoryPresent(tools, create: true);
        if (!existing) Install(folder, id, files);

        // Publishing the binding is last. A failed setup cannot activate a partial install.
        try
        {
            if (ValidateStore(folder) != id || previous != ReadBinding(repository))
                throw new IOException("Store or binding changed during setup; check --observatory status.");
            string temporary = file + "." + Guid.NewGuid().ToString("N");
            Create(temporary, binding);
            File.Move(temporary, file, overwrite: previous != null);
        }
        catch (Exception ex)
        {
            throw new IOException($"Could not activate {folder}. {ex.Message} Fix the problem, then repeat setup for that folder.", ex);
        }
        Console.WriteLine($"Observatory {(existing ? "reattached" : "installed")} for future game launches: {folder}\n" +
            $"Store {id}. See README.md there. Start the viewer, then use --observatory status.");
    }

    private static Dictionary<string, byte[]> Templates(string templates)
    {
        var files = new Dictionary<string, byte[]>();
        foreach (string name in new[] { "README.md", "SCHEMA.md", "GLOSSARY.md", "policy.json" })
            files.Add(name, Read(Path.Combine(templates, name), 262144));
        _ = Json(Path.Combine(templates, "policy.json"));
        string schemas = Path.Combine(templates, "schemas", "v1");
        RequireDirectory(schemas);
        foreach (string path in Directory.EnumerateFiles(schemas, "*.schema.json"))
        {
            if (files.Count >= 132) throw new IOException("Too many Observatory schemas.");
            string source = LocalPath(path);
            files.Add(Path.Combine("schemas", "v1", Path.GetFileName(source)), Read(source, 262144));
        }
        if (files.Count == 4) throw new IOException($"Missing *.schema.json templates in {schemas}");
        return files;
    }

    private static void Install(string folder, string id, Dictionary<string, byte[]> files)
    {
        string parent = Path.GetDirectoryName(folder)!;
        DirectoryPresent(parent, create: true);
        string stage = Path.Combine(parent, ".observatory-" + Guid.NewGuid().ToString("N"));
        DirectoryPresent(Path.Combine(stage, "schemas", "v1"), create: true);
        foreach (string name in Folders) DirectoryPresent(Path.Combine(stage, name), create: true);
        foreach (var (name, bytes) in files) Create(Path.Combine(stage, name), bytes);
        Create(Path.Combine(stage, "index.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = Format, schemaVersion = 1, storeId = id
        }));
        RequireDirectory(stage);
        Directory.Move(stage, folder); // Same parent; never merge with or overwrite an existing folder.
    }

    private static string ValidateStore(string folder)
    {
        string index = Path.Combine(folder, "index.json");
        JsonElement marker = Json(index);
        if (marker.EnumerateObject().Count() != 3 || Text(marker, "format") != Format ||
            !VersionOne(marker) || !IsId(Text(marker, "storeId")))
            throw new IOException($"Not a v1 Observatory index: {index}. {SetupHint}");
        foreach (string name in Folders) RequireDirectory(Path.Combine(folder, name));
        _ = FilePresent(Path.Combine(folder, ".writer.lock")); // optional, but never a link
        _ = Json(Path.Combine(folder, "policy.json")); // Policy fields and limits belong to the service.
        return Text(marker, "storeId")!;
    }

    private static bool VersionOne(JsonElement json) => json.TryGetProperty("schemaVersion", out var version) &&
        version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int n) && n == 1;

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed record Viewer(string RunId, string State, DateTimeOffset Heartbeat, string? Error);

    private static Viewer Inspect(string directory, string viewerId)
    {
        string path = Path.Combine(directory, "status.json");
        JsonElement json = Json(path);
        string? run = Text(json, "runId"), state = Text(json, "status");
        if (!VersionOne(json) || Text(json, "viewerId") != viewerId || !IsId(run) ||
            state is not ("starting" or "running" or "paused" or "closed" or "error") ||
            !json.TryGetProperty("heartbeatUtc", out var time) || time.ValueKind != JsonValueKind.String ||
            !time.TryGetDateTimeOffset(out var heartbeat))
            throw new IOException($"Invalid viewer status: {path}");
        if (state != "closed" && Math.Abs((DateTimeOffset.UtcNow - heartbeat).TotalSeconds) > 30) state = "stale";
        string? error = Text(json, "lastError");
        if (error != null) error = new string(error.Take(512).Where(c => !char.IsControl(c)).ToArray());
        return new Viewer(run!, state, heartbeat, error);
    }

    private static void Status(Binding store)
    {
        Console.WriteLine($"Observatory enabled: {store.Folder}\nStore {store.StoreId}");
        string live = Path.Combine(store.Folder, "live");
        bool found = false;
        foreach (string directory in Directory.EnumerateDirectories(live))
        {
            string id = Path.GetFileName(directory);
            if (!IsId(id)) continue;
            found = true;
            try
            {
                var viewer = Inspect(directory, id);
                Console.WriteLine($"{id} {viewer.State}  run {viewer.RunId}  heartbeat {viewer.Heartbeat:O}");
                if (!string.IsNullOrEmpty(viewer.Error)) Console.WriteLine($"  Last error: {viewer.Error}");
            }
            catch (Exception ex) { Console.WriteLine($"{id} unavailable: {ex.Message}"); }
        }
        if (!found) Console.WriteLine("No viewer statuses yet. Start Genepool normally from this installation.");
    }

    private static void Request(Binding store, string id)
    {
        string directory = Path.Combine(store.Folder, "live", id);
        Viewer viewer = Inspect(directory, id);
        if (viewer.State is not ("running" or "paused"))
            throw new IOException($"Viewer is {viewer.State}. Use --observatory status to find a fresh running or paused viewer.");
        string file = Path.Combine(directory, "capture.request");
        if (FilePresent(file)) throw new IOException($"Request already present; left unchanged. Check {directory}\\status.json.");
        Create(file, []);
        Console.WriteLine($"Capture requested for {id}; check live/{id}/status.json for a new latestCapture or an error.");
    }
}
