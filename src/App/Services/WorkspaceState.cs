using Lexql.Core.Abstractions;
using Lexql.Core.Connections;
using ConnectionProfile = Lexql.Core.Abstractions.ConnectionProfile;

namespace Lexql.App.Services;

public sealed class WorkspaceState
{
    private readonly IDatabaseProvider _provider;
    private readonly IConnectionProfileStore _store;
    private readonly SessionStore _sessions;
    private bool _restoring;

    public WorkspaceState(IDatabaseProvider provider, IConnectionProfileStore store, SessionStore sessions)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(sessions);
        _provider = provider;
        _store = store;
        _sessions = sessions;
    }

    public List<ServerConnection> Connections { get; } = [];

    public List<QueryTab> Tabs { get; } = [];

    public List<ConnectionProfile> SavedProfiles { get; private set; } = [];

    public string? ActiveConnectionId { get; private set; }

    public string? ActiveTabId { get; private set; }

    public string? LastError { get; private set; }

    public string TreeFilter { get; private set; } = string.Empty;

    public void SetTreeFilter(string? value)
    {
        TreeFilter = value ?? string.Empty;
        Notify();
    }

    public string ProviderId => _provider.Id;

    public IReadOnlyList<ConnectionField> Fields => _provider.DescribeConnectionFields();

    public ServerConnection? Active => Connections.FirstOrDefault(c => c.Id == ActiveConnectionId);

    public QueryTab? ActiveTab => Tabs.FirstOrDefault(t => t.Id == ActiveTabId);

    public event Action? Changed;

    public Func<Task>? FlushActiveTab { get; set; }

    public async Task SwitchTabAsync(string id)
    {
        if (id == ActiveTabId)
        {
            return;
        }

        if (FlushActiveTab is not null)
        {
            await FlushActiveTab();
        }

        ActiveTabId = id;
        SaveSession();
        Notify();
    }

    public async Task InitializeAsync()
    {
        SavedProfiles = (await _store.LoadAllAsync(CancellationToken.None)).ToList();
        await RestoreSessionAsync();
        Notify();
    }

    private async Task RestoreSessionAsync()
    {
        var session = _sessions.Load();
        if (session is null || (session.Tabs.Count == 0 && session.Connections.Count == 0))
        {
            return;
        }

        _restoring = true;
        try
        {
            var idByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in session.Connections.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var profile = SavedProfiles.FirstOrDefault(
                    p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (profile is null)
                {
                    continue;
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var server = await OpenServerAsync(profile, cts.Token);
                if (server is not null)
                {
                    idByName[name] = server.Id;
                }
            }

            string? activeId = null;
            foreach (var saved in session.Tabs)
            {
                var connectionId = saved.ConnectionName is { } name && idByName.TryGetValue(name, out var id)
                    ? id
                    : null;

                var tab = new QueryTab
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ConnectionId = connectionId,
                    Database = saved.Database,
                    Title = saved.Title,
                    FilePath = saved.FilePath,
                    Sql = saved.Sql,
                    Dirty = false,
                };

                Tabs.Add(tab);
                if (saved.Active)
                {
                    activeId = tab.Id;
                }
            }

            if (Tabs.Count > 0)
            {
                ActiveTabId = activeId ?? Tabs[0].Id;
            }
        }
        finally
        {
            _restoring = false;
        }
    }

    private void SaveSession()
    {
        if (_restoring)
        {
            return;
        }

        var tabs = Tabs.Select(t => new SessionTab(
            t.Title,
            ConnectionFor(t)?.Name,
            t.Database,
            t.FilePath,
            t.Sql,
            t.Id == ActiveTabId)).ToList();

        var connections = Connections.Select(c => c.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _sessions.Save(new WorkspaceSession(connections, tabs));
    }

    public void PersistSession() => SaveSession();

    public void SetActiveConnection(string id)
    {
        ActiveConnectionId = id;
        Notify();
    }

    public void SetActiveTab(string id)
    {
        ActiveTabId = id;
        Notify();
    }

    public ServerConnection? ConnectionFor(QueryTab tab) =>
        tab.ConnectionId is null ? null : Connections.FirstOrDefault(c => c.Id == tab.ConnectionId);

    public async Task<bool> ConnectAsync(ConnectionProfile profile)
    {
        var server = await OpenServerAsync(profile, CancellationToken.None);
        if (server is null)
        {
            Notify();
            return false;
        }

        if (Tabs.Count == 0)
        {
            AddTab(server.Id);
        }
        else if (ActiveTab is { ConnectionId: null } tab)
        {
            tab.ConnectionId = server.Id;
            tab.Database = server.DefaultNamespace;
        }

        SaveSession();
        Notify();
        return true;
    }

    private async Task<ServerConnection?> OpenServerAsync(ConnectionProfile profile, CancellationToken ct)
    {
        LastError = null;
        try
        {
            var connection = await _provider.ConnectAsync(profile, ct);
            profile.Settings.TryGetValue("database", out var database);
            var server = new ServerConnection
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = profile.Name,
                Connection = connection,
                DefaultNamespace = string.IsNullOrWhiteSpace(database) ? null : database,
                Roots = await connection.ObjectExplorer.GetRootsAsync(ct),
            };

            Connections.Add(server);
            ActiveConnectionId = server.Id;
            return server;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    public async Task SaveProfileAsync(ConnectionProfile profile)
    {
        SavedProfiles.RemoveAll(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        SavedProfiles.Add(profile);
        await _store.SaveAllAsync(SavedProfiles, CancellationToken.None);
        Notify();
    }

    public async Task<IReadOnlyList<ServerInfoItem>> GetServerInfoAsync(string connectionId, CancellationToken ct)
    {
        var server = Connections.FirstOrDefault(c => c.Id == connectionId);
        var info = server?.Connection.GetService<IServerInfoProvider>();
        return info is null ? [] : await info.GetServerInfoAsync(ct);
    }

    public async Task<IReadOnlyList<ObjectIndexItem>> GetObjectIndexAsync(string connectionId, CancellationToken ct)
    {
        var server = Connections.FirstOrDefault(c => c.Id == connectionId);
        if (server is null)
        {
            return [];
        }

        if (server.ObjectIndex is { } cached && server.ObjectIndexToken == server.RefreshToken)
        {
            return cached;
        }

        var reader = server.Connection.GetService<Lexql.Core.Relational.IRelationalSchemaReader>();
        if (reader is null)
        {
            return [];
        }

        var items = new List<ObjectIndexItem>();
        foreach (var ns in server.Roots.Where(r => r.Kind == DatabaseObjectKind.Namespace))
        {
            try
            {
                var model = await reader.LoadAsync(ns.Name, ct);
                items.AddRange(model.Tables.Select(t => new ObjectIndexItem(ns.Name, t.Name, false)));
                items.AddRange(model.Views.Select(v => new ObjectIndexItem(ns.Name, v.Name, true)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        server.ObjectIndex = items;
        server.ObjectIndexToken = server.RefreshToken;
        return items;
    }

    public async Task RefreshConnectionAsync(string connectionId)
    {
        var server = Connections.FirstOrDefault(c => c.Id == connectionId);
        if (server is null)
        {
            return;
        }

        server.Roots = await server.Connection.ObjectExplorer.GetRootsAsync(CancellationToken.None);
        server.RefreshToken++;
        Notify();
    }

    public async Task RefreshAllAsync()
    {
        SavedProfiles = (await _store.LoadAllAsync(CancellationToken.None)).ToList();

        foreach (var server in Connections)
        {
            server.Roots = await server.Connection.ObjectExplorer.GetRootsAsync(CancellationToken.None);
            server.RefreshToken++;
        }

        Notify();
    }

    public async Task DisconnectAsync(string connectionId)
    {
        var server = Connections.FirstOrDefault(c => c.Id == connectionId);
        if (server is null)
        {
            return;
        }

        Connections.Remove(server);
        await server.Connection.DisposeAsync();

        foreach (var tab in Tabs.Where(t => t.ConnectionId == connectionId))
        {
            tab.ConnectionId = null;
            DisposeCursor(tab);
        }

        if (ActiveConnectionId == connectionId)
        {
            ActiveConnectionId = Connections.FirstOrDefault()?.Id;
        }

        SaveSession();
        Notify();
    }

    public QueryTab AddTab(string? connectionId = null)
    {
        var id = connectionId ?? ActiveConnectionId;
        var tab = new QueryTab
        {
            Id = Guid.NewGuid().ToString("N"),
            ConnectionId = id,
            Database = Connections.FirstOrDefault(c => c.Id == id)?.DefaultNamespace,
            Title = $"Query {Tabs.Count + 1}",
        };

        Tabs.Add(tab);
        ActiveTabId = tab.Id;
        SaveSession();
        Notify();
        return tab;
    }

    public QueryTab OpenFileTab(string path, string content)
    {
        var id = ActiveConnectionId;
        var tab = new QueryTab
        {
            Id = Guid.NewGuid().ToString("N"),
            ConnectionId = id,
            Database = Connections.FirstOrDefault(c => c.Id == id)?.DefaultNamespace,
            Title = Path.GetFileName(path),
            FilePath = path,
            Sql = content,
            Dirty = false,
        };

        Tabs.Add(tab);
        ActiveTabId = tab.Id;
        SaveSession();
        Notify();
        return tab;
    }

    public QueryTab OpenTableData(string connectionId, string schema, string table)
    {
        var sql = $"SELECT * FROM `{schema.Replace("`", "``")}`.`{table.Replace("`", "``")}`";
        var tab = new QueryTab
        {
            Id = Guid.NewGuid().ToString("N"),
            ConnectionId = connectionId,
            Database = schema,
            Title = table,
            Sql = sql,
            PendingRun = true,
        };

        Tabs.Add(tab);
        ActiveTabId = tab.Id;
        SaveSession();
        Notify();
        return tab;
    }

    public void CloseTab(string tabId)
    {
        var tab = Tabs.FirstOrDefault(t => t.Id == tabId);
        if (tab is null)
        {
            return;
        }

        DisposeCursor(tab);
        Tabs.Remove(tab);
        if (ActiveTabId == tabId)
        {
            ActiveTabId = Tabs.LastOrDefault()?.Id;
        }

        SaveSession();
        Notify();
    }

    public void CloseTabs(IEnumerable<string> ids)
    {
        var wanted = ids.ToHashSet();
        bool ShouldClose(QueryTab t) => wanted.Contains(t.Id) && !HasUnsavedWork(t);

        foreach (var tab in Tabs.Where(ShouldClose))
        {
            DisposeCursor(tab);
        }

        Tabs.RemoveAll(ShouldClose);

        if (ActiveTabId is { } active && Tabs.All(t => t.Id != active))
        {
            ActiveTabId = Tabs.LastOrDefault()?.Id;
        }

        SaveSession();
        Notify();
    }

    public IEnumerable<string> OtherTabIds(string keepId) =>
        Tabs.Where(t => t.Id != keepId).Select(t => t.Id);

    public IEnumerable<string> TabIdsRightOf(string tabId)
    {
        var index = Tabs.FindIndex(t => t.Id == tabId);
        return index < 0 ? [] : Tabs.Skip(index + 1).Select(t => t.Id);
    }

    private static bool HasUnsavedWork(QueryTab tab) => tab.Dirty && !string.IsNullOrWhiteSpace(tab.Sql);

    private static void DisposeCursor(QueryTab tab)
    {
        var cursor = tab.Cursor;
        tab.Cursor = null;
        tab.HasMore = false;
        if (cursor is not null)
        {
            _ = cursor.DisposeAsync();
        }
    }

    private void Notify() => Changed?.Invoke();
}

public readonly record struct ObjectRef(string Namespace, string Name);
