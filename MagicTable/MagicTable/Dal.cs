using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace MagicTable;

public class Logger(string @for)
{
    public void Write(LogLevel level, string msg,
        [CallerMemberName] string callerName = "",
        [CallerLineNumber] int callerLine = 0,
        [CallerFilePath] string callerFile = "")
    {
        Console.WriteLine($"{@for}: {callerName} {Path.GetFileName(callerFile)}:{callerLine} {level}: {msg}");
    }
}

public static class Dal
{
    // MAGICTABLE_DB if set, else the server's copy, else the first AllPrintings.sqlite found walking up from the
    // working directory or the app's directory (so tools run from a dev checkout on any machine find the repo's copy).
    static string dbPath = FindDb();

    private static string FindDb()
    {
        if (Environment.GetEnvironmentVariable("MAGICTABLE_DB") is { Length: > 0 } env) return env;
        const string server = "/home/hailey/Projects/MagicTable/AllPrintings.sqlite";
        if (File.Exists(server)) return server;
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "AllPrintings.sqlite")))
                    return Path.Combine(dir.FullName, "AllPrintings.sqlite");
        return server;
    }
    internal static readonly string ConnectionString = $"Data Source={dbPath};";
    private static Logger Log = new("Dal");

    [StackTraceHidden]
    private static T? TryOrDefault<T>(Func<T> act)
    {
        try
        {
            return act();
        }
        catch (Exception ex)
        {
            Log.Write(LogLevel.Error, ex.ToString());
            return default;
        }
    }


    /// <summary>True if <paramref name="artUuid"/> is a known Scryfall scryfallId.</summary>
    public static bool IsArtUuidValid(string? artUuid) => TryOrDefault(() =>
    {
        if (string.IsNullOrWhiteSpace(artUuid)) return false;
        
        // lang=sql
        const string qry =
            """
            SELECT EXISTS (
            	SELECT * FROM cardIdentifiers WHERE scryfallId = @art_uuid
            ) OR EXISTS (
            	SELECT * FROM tokenIdentifiers WHERE scryfallId = @art_uuid
            )
            """;

        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@art_uuid", artUuid);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            return reader.GetBoolean(0);
        }

        Log.Write(LogLevel.Error, $"Could not find {artUuid}");
        return false;
    });

    /// <summary>True if <paramref name="cardBackUuid"/> is a known Scryfall scryfallCardBackId.</summary>
    public static bool IsCardBackUuidValid(string? cardBackUuid) => TryOrDefault(() =>
    {
        if (string.IsNullOrWhiteSpace(cardBackUuid)) return false;

        // lang=sql
        const string qry =
            """
            SELECT EXISTS (
            	SELECT * FROM cardIdentifiers WHERE scryfallCardBackId = @card_back_uuid
            ) OR EXISTS (
            	SELECT * FROM tokenIdentifiers WHERE scryfallCardBackId = @card_back_uuid
            )
            """;

        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@card_back_uuid", cardBackUuid);

        return Convert.ToBoolean(command.ExecuteScalar());
    });

    /// <summary>MTGJson cards.uuid for the card named <paramref name="name"/>, or null if not found.</summary>
    public static string? FindCardUuid(string? name) => TryOrDefault(() =>
    {
        if (name == null) return null;
        // Multi-face cards have one row per face sharing the full "A // B" name; ORDER BY side picks the
        // front (side 'a', or NULL for single-faced cards). Fall back to faceName for decks that only list the front.
        // lang=sql
        var qry = """SELECT uuid FROM cards WHERE name = @card_name ORDER BY side LIMIT 1""";
        // lang=sql
        var faceQry = """SELECT uuid FROM cards WHERE faceName = @card_name AND side = 'a' LIMIT 1""";
        // Some names contain double quotes (Kongming, "Sleeping Dragon") that Cockatrice decks leave out.
        // lang=sql
        var unquotedQry = """SELECT uuid FROM cards WHERE REPLACE(name, '"', '') = REPLACE(@card_name, '"', '') ORDER BY side LIMIT 1""";
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        foreach (var q in new[] { qry, faceQry, unquotedQry })
        {
            using var command = connection.CreateCommand();
            command.CommandText = q;
            command.Parameters.AddWithValue("@card_name", name);
            if (command.ExecuteScalar() is string uuid) return uuid;
        }

        Log.Write(LogLevel.Error, $"Could not find {name}");
        return null;
    });

    /// <summary>MTGJson layout of the card: "normal", "split", "aftermath", "transform", etc.</summary>
    public static string? GetLayout(string? cardUuid) => TryOrDefault(() =>
    {
        if (cardUuid == null) return null;
        // language=sql
        var qry = """SELECT layout FROM cards WHERE uuid = @card_uuid""";
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@card_uuid", cardUuid);

        return command.ExecuteScalar() as string;
    });

    // Layouts where both faces are printed on one physical card (so there is no card-back design).
    private const string DoubleFacedLayouts = "('transform', 'modal_dfc', 'reversible_card')";

    /// <summary>MTGJson cards.uuid of the back face if <paramref name="cardUuid"/> is the front of a double-faced card, else null.</summary>
    public static string? GetBackFaceCardUuid(string? cardUuid) => TryOrDefault(() =>
    {
        if (cardUuid == null) return null;
        // language=sql
        var qry = $"""SELECT otherFaceIds FROM cards WHERE uuid = @card_uuid AND side = 'a' AND layout IN {DoubleFacedLayouts}""";
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@card_uuid", cardUuid);

        return command.ExecuteScalar() is string ids ? ids.Split(',')[0].Trim() : null;
    });

    /// <summary>True if the Scryfall scryfallId belongs to a double-faced printing, i.e. Scryfall can serve its back face image.</summary>
    public static bool IsDoubleFacedArtUuid(string? artUuid) => TryOrDefault(() =>
    {
        if (string.IsNullOrWhiteSpace(artUuid)) return false;
        // lang=sql
        var qry =
            $"""
            SELECT EXISTS (
            	SELECT * FROM cardIdentifiers i JOIN cards c ON c.uuid = i.uuid
            	WHERE i.scryfallId = @art_uuid AND c.layout IN {DoubleFacedLayouts}
            ) OR EXISTS (
            	SELECT * FROM tokenIdentifiers i JOIN tokens t ON t.uuid = i.uuid
            	WHERE i.scryfallId = @art_uuid AND t.layout = 'double_faced_token'
            )
            """;
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@art_uuid", artUuid);

        return Convert.ToBoolean(command.ExecuteScalar());
    });

    /// <summary>Scryfall scryfallCardBackId for the MTGJson <paramref name="cardUuid"/>; null for double-faced cards.</summary>
    public static string? GetCardBackUuid(string? cardUuid) => TryOrDefault(() =>
    {
        if (cardUuid == null) return null;
        // language=sql
        var qry = """SELECT scryfallCardBackId FROM cardIdentifiers WHERE uuid = @card_uuid""";
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@card_uuid", cardUuid);

        // Double-faced cards have no card back, so this is NULL/empty for them.
        return command.ExecuteScalar() is string { Length: > 0 } cardBackUuid ? cardBackUuid : null;
    });

    /// <summary>Card (or token) name for a Scryfall scryfallId, for log lines; null if unknown.</summary>
    public static string? GetNameOfArtUuid(string? artUuid) => TryOrDefault(() =>
    {
        if (string.IsNullOrWhiteSpace(artUuid)) return null;
        // lang=sql
        const string qry =
            """
            SELECT name FROM (
            	SELECT c.name FROM cardIdentifiers i JOIN cards c ON c.uuid = i.uuid WHERE i.scryfallId = @art_uuid
            	UNION ALL
            	SELECT t.name || ' token' FROM tokenIdentifiers i JOIN tokens t ON t.uuid = i.uuid WHERE i.scryfallId = @art_uuid
            ) LIMIT 1
            """;
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@art_uuid", artUuid);
        return command.ExecuteScalar() as string;
    });

    /// <summary>Scryfall scryfallId (art) for the MTGJson <paramref name="cardUuid"/>.</summary>
    public static string? GetArtUuid(string? cardUuid) => TryOrDefault(() =>
    {
        if (cardUuid == null) return null;
        // language=sql
        var qry = """SELECT scryfallId FROM cardIdentifiers WHERE uuid = @card_uuid""";
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = qry;
        command.Parameters.AddWithValue("@card_uuid", cardUuid);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            return reader.GetString(0);
        }

        Log.Write(LogLevel.Error, $"Could not find {cardUuid}");
        return null;
    });
}