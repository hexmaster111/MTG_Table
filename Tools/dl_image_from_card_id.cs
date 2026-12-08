#:package Microsoft.Data.Sqlite@10.0.0

using Microsoft.Data.Sqlite;

string dbPath = "AllPrintings.sqlite";
string connectionString = $"Data Source={dbPath};";

using var connection = new SqliteConnection(connectionString);
connection.Open();

using var command = connection.CreateCommand();
command.CommandText =
"""
    SELECT scryfallId FROM cardIdentifiers AS ci WHERE ci.uuid = @card_uuid;
""";


string uuid = "004adf9a-b59a-5d56-9093-df73b9929bb1";

command.Parameters.AddWithValue("@card_uuid", uuid);

using var reader = command.ExecuteReader();
while (reader.Read())
{
    Console.WriteLine(reader.GetString(0));
}



public static class MagicTableDownloader
{
    private static readonly HttpClient Client = new HttpClient();

    public static async Task DownloadCardImageAsync(string scryfallUuid, string version, string outputPath)
    {
        string url = $"https://api.scryfall.com/cards/{scryfallUuid}?format=image&version={version}";
        Console.WriteLine(url);

        // HttpClient follows the 302 redirect to cards.scryfall.io automatically
        using HttpResponseMessage response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        await using Stream contentStream = await response.Content.ReadAsStreamAsync();
        await using FileStream fileStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await contentStream.CopyToAsync(fileStream);
    }
}
