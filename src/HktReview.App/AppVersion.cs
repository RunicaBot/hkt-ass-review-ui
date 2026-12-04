using System.Reflection;
using System.Text;

namespace HktReview.App;

/// <summary>Assembly version, plus the first 7 hex digits of a source revision when the build embedded one.</summary>
public static class AppVersion
{
    public static string Current()
    {
        var assembly = typeof(AppVersion).Assembly;
        var version = assembly.GetName().Version?.ToString() ?? "0.0.0.0";
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var sha = ShortSha(info);
        return sha is null ? version : version + "+" + sha;
    }

    private static string? ShortSha(string? informational)
    {
        if (string.IsNullOrEmpty(informational))
        {
            return null;
        }

        var plus = informational.LastIndexOf('+');
        if (plus < 0 || plus == informational.Length - 1)
        {
            return null;
        }

        var hex = new StringBuilder();
        foreach (var character in informational[(plus + 1)..])
        {
            if (character is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F'))
            {
                hex.Append(char.ToLowerInvariant(character));
                if (hex.Length == 7)
                {
                    return hex.ToString();
                }

                continue;
            }

            break;
        }

        return null;
    }
}
