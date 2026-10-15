using HktReview.App;
using HktReview.Domain;
using HktReview.IO;

Console.WriteLine("HKT ASS Review UI — planning stub");
Console.WriteLine("This build does not play video, parse ASS, or write patches.");
Console.WriteLine();
Console.WriteLine("Projects:");
Console.WriteLine("- HktReview.Domain  cues, patch ops, hints, speaker decisions");
Console.WriteLine("- HktReview.IO      file contracts (stubs)");
Console.WriteLine("- HktReview.App     this stub; Avalonia + LibVLC replace it later");
Console.WriteLine();
Console.WriteLine("Surfaces:");

foreach (ReviewSurface surface in ReviewSurfaces.All)
{
    Console.WriteLine($"- {surface.Title}: {surface.Purpose}");
}

Console.WriteLine();
Console.WriteLine("Show-relative outputs:");
Console.WriteLine($"- {ShowPaths.SubtitlePatch}");
Console.WriteLine($"- {ShowPaths.SpeakerDecisions}");
Console.WriteLine();
Console.WriteLine("Distinct speaker pairs:");

foreach (DistinctSpeakerPair pair in DistinctSpeakerPairs.All)
{
    string people = string.Join(", ", pair.Speakers.Select(speaker => speaker.Japanese));
    Console.WriteLine($"- {pair.GivenName}: {people}");
}

Console.WriteLine();
Console.WriteLine("See SPEC.md.");
