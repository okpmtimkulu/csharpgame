using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoLive.Api.Game;

/// <summary>Everything that has to survive a restart.</summary>
public sealed class SaveGame
{
    public string Player { get; set; } = "";
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public bool UnlockAll { get; set; }
    public Dictionary<string, QuestProgress> Quests { get; set; } = [];
    public Dictionary<string, BoardAnswer> Board { get; set; } = [];
    public Dictionary<string, DateTime> Badges { get; set; } = [];
    public List<Deployment> Deployments { get; set; } = [];
    public int Builds { get; set; } = 1000;
    public string? Lab { get; set; }
    public bool LabDeployed { get; set; }
}

public sealed class QuestProgress
{
    /// <summary>What is in the editor.</summary>
    public string? Draft { get; set; }
    /// <summary>What is in production.</summary>
    public string? Shipped { get; set; }
    /// <summary>JavaScript produced in the browser from a shipped Angular component.</summary>
    public string? Script { get; set; }
    public int Stars { get; set; }
    public int Xp { get; set; }
    public int HintsUsed { get; set; }
    public bool SolutionSeen { get; set; }
    public int Runs { get; set; }
    public int Releases { get; set; }
    public bool WingmanAsked { get; set; }
    /// <summary>The answer the player gave about Wingman's suggestion. Null until they decide.</summary>
    public int? WingmanAnswer { get; set; }
    public bool WingmanRight { get; set; }
    public DateTime? ShippedAt { get; set; }
    /// <summary>Lines marked in a review: right ones and wrong ones.</summary>
    public List<int> ReviewFound { get; set; } = [];
    public List<int> ReviewWrong { get; set; } = [];

    [JsonIgnore] public bool IsShipped => ShippedAt is not null;
}

public sealed record BoardAnswer(int Answer, bool Right);

/// <param name="Status">live, retired, stopped or rolledBack.</param>
public sealed record Deployment(int Build, string Quest, string Title, string Image, DateTime At, string Status, double Seconds, string? Note = null);

/// <summary>Keeps the save game in memory and on disk.</summary>
public sealed class GameStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly Lock _gate = new();
    private readonly string _path;
    private SaveGame _game;

    public GameStore(GamePaths paths)
    {
        _path = paths.SaveGame;
        _game = Load(_path);
    }

    public event Action? Changed;

    public T Read<T>(Func<SaveGame, T> read) { lock (_gate) return read(_game); }

    public T Update<T>(Func<SaveGame, T> change)
    {
        T result;
        lock (_gate)
        {
            result = change(_game);
            Save();
        }
        Changed?.Invoke();
        return result;
    }

    public void Update(Action<SaveGame> change) => Update(game => { change(game); return true; });

    /// <summary>Saves without telling the client. For changes it made itself, such as typing.</summary>
    public void Quietly(Action<SaveGame> change)
    {
        lock (_gate)
        {
            change(_game);
            Save();
        }
    }

    public void Reset() => Update(_ => _game = new SaveGame());

    private void Save()
    {
        // Write beside the old file and then swap, so a crash never leaves half a save game.
        var temporary = _path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_game, Json));
        File.Move(temporary, _path, overwrite: true);
    }

    private static SaveGame Load(string path)
    {
        if (!File.Exists(path)) return new SaveGame();
        try { return JsonSerializer.Deserialize<SaveGame>(File.ReadAllText(path), Json) ?? new SaveGame(); }
        catch (JsonException)
        {
            // Keep the unreadable file, in case it can be repaired by hand.
            File.Copy(path, path + ".broken", overwrite: true);
            return new SaveGame();
        }
    }
}

public sealed record GamePaths(string Folder)
{
    public string SaveGame => Path.Combine(Folder, "game.json");
    public string Systems => Path.Combine(Folder, "systems.json");
    public string Database => Path.Combine(Folder, "bank.db");
}
