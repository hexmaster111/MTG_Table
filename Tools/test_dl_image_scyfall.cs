using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;



class Program
{
    private static readonly HttpClient Client = new HttpClient();

    static async Task Main()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("MagicTable/1.0");
        Client.DefaultRequestHeaders.Accept.ParseAdd("*/*");

        string uuid = "4ed6122e-670f-4b02-a774-2c230f369147";
        string version = "png"; // Options: png, large, normal, small, art_crop, border_crop
        string outputPath = $"{uuid}.{version}";

        await DownloadCardImageAsync(uuid, version, outputPath);
        Console.WriteLine($"Saved to {outputPath}");
    }

    static async Task DownloadCardImageAsync(string scryfallUuid, string version, string outputPath)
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
