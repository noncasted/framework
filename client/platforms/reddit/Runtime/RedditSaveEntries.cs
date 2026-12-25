namespace Global.Publisher.Reddit;

// The saves of the player as one JSON text, the format of ItchSaves: an entry per type (its full name -> its JsonUtility
// JSON).
public class RedditSaveEntries
{
    private readonly JsonSaveEntries _entries = new("RedditSaves");

    public bool TryGet(string key, out string json)
    {
        return _entries.TryGet(key, out json);
    }

    public void Set(string key, string json)
    {
        _entries.Set(key, json);
    }

    public void Remove(string key)
    {
        _entries.Remove(key);
    }

    public string Write()
    {
        return _entries.Write();
    }

    public void Read(string raw)
    {
        _entries.Read("the saves", raw);
    }

    public static T Parse<T>(string key, string json) where T : class
    {
        return JsonSaveEntries.Parse<T>("RedditSaves", key, json);
    }
}
