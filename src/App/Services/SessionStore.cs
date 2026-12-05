using System.Text.Json;
using Microsoft.Maui.Storage;

namespace Lexql.App.Services;

public sealed record SessionTab(
    string Title,
    string? ConnectionName,
    string? Database,
    string? FilePath,
    string Sql,
    bool Active);

public sealed record WorkspaceSession(
    IReadOnlyList<string> Connections,
    IReadOnlyList<SessionTab> Tabs);

public sealed class SessionStore
{
    private readonly string _path;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public SessionStore()
        : this(Path.Combine(FileSystem.AppDataDirectory, "session.json"))
    {
    }

    public SessionStore(string path) => _path = path;

    public WorkspaceSession? Load()
    {
        try
        {
            return File.Exists(_path)
                ? JsonSerializer.Deserialize<WorkspaceSession>(File.ReadAllText(_path))
                : null;
        }
        catch
        {
            return null;
        }
    }

    public void Save(WorkspaceSession session)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(session, Options));
        }
        catch
        {
        }
    }
}
