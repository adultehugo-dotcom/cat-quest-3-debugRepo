using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

public sealed class FileSaveStorage : ISaveStorage
{
    private static string ResolvePath(string key) => $"user://{key}";

    public bool Exists(string key) => global::Godot.FileAccess.FileExists(ResolvePath(key));

    public string? Read(string key)
    {
        string path = ResolvePath(key);
        if (!global::Godot.FileAccess.FileExists(path)) return null;
        using var file = global::Godot.FileAccess.Open(path, global::Godot.FileAccess.ModeFlags.Read);
        return file?.GetAsText();
    }

    public void Write(string key, string content)
    {
        using var file = global::Godot.FileAccess.Open(ResolvePath(key), global::Godot.FileAccess.ModeFlags.Write);
        file?.StoreString(content);
    }

    public void Delete(string key)
    {
        string path = ResolvePath(key);
        if (global::Godot.FileAccess.FileExists(path))
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }
}
