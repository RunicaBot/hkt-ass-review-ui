using System.Globalization;

namespace HktReview.Domain;

/// <summary>
/// ASS clock: <c>H:MM:SS.cc</c> centiseconds on the LOD timeline.
/// Identity strings stay verbatim. New timestamps and hint joins use
/// <see cref="Format"/>.
/// </summary>
public static class AssClock
{
    public static bool TryParse(string? text, out int centiseconds)
    {
        centiseconds = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        var dot = value.LastIndexOf('.');
        if (dot <= 0 || dot == value.Length - 1)
        {
            return false;
        }

        var fraction = value[(dot + 1)..];
        if (fraction.Length is < 1 or > 3 || !fraction.All(char.IsAsciiDigit))
        {
            return false;
        }

        var clock = value[..dot].Split(':');
        if (clock.Length != 3
            || !int.TryParse(clock[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(clock[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            || !int.TryParse(clock[2], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || hours < 0
            || minutes is < 0 or > 59
            || seconds is < 0 or > 59)
        {
            return false;
        }

        var fractionValue = int.Parse(fraction, CultureInfo.InvariantCulture);
        var fractionCs = fraction.Length switch
        {
            1 => fractionValue * 10,
            2 => fractionValue,
            _ => (int)Math.Round(fractionValue / 10.0, MidpointRounding.AwayFromZero),
        };

        centiseconds = ((((hours * 60) + minutes) * 60) + seconds) * 100 + fractionCs;
        return true;
    }

    public static int Parse(string text)
    {
        if (!TryParse(text, out var centiseconds))
        {
            throw new FormatException($"Not an ASS time: {text}");
        }

        return centiseconds;
    }

    public static string Format(int centiseconds)
    {
        if (centiseconds < 0)
        {
            centiseconds = 0;
        }

        var cs = centiseconds % 100;
        var totalSeconds = centiseconds / 100;
        var seconds = totalSeconds % 60;
        var totalMinutes = totalSeconds / 60;
        var minutes = totalMinutes % 60;
        var hours = totalMinutes / 60;
        return $"{hours}:{minutes:00}:{seconds:00}.{cs:00}";
    }

    public static string Canonical(string text) => Format(Parse(text));

    public static bool SameInstant(string? left, string? right)
    {
        if (TryParse(left, out var leftCs) && TryParse(right, out var rightCs))
        {
            return leftCs == rightCs;
        }

        return string.Equals(left?.Trim(), right?.Trim(), StringComparison.Ordinal);
    }

    public static double ToSeconds(string text) => Parse(text) / 100.0;

    public static string FromSeconds(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var centiseconds = (int)Math.Round(seconds * 100, MidpointRounding.AwayFromZero);
        return Format(centiseconds);
    }
}
