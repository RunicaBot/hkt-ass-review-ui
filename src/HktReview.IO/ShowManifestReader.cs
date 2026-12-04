using System.Text.Json;
using HktReview.Domain;

namespace HktReview.IO;

public sealed class ShowManifestReader : IShowManifestReader
{
    public ShowManifest Read(string showDirectory)
    {
        var path = Path.Combine(showDirectory, ShowPaths.Manifest);
        using var stream = File.OpenRead(path);
        var manifest = JsonSerializer.Deserialize<ShowManifest>(stream, ReviewJson.Options)
            ?? throw new FormatException("show.json is empty.");
        if (string.IsNullOrWhiteSpace(manifest.Title) || string.IsNullOrWhiteSpace(manifest.Ass))
        {
            throw new FormatException("show.json needs title and ass.");
        }

        return manifest;
    }
}
