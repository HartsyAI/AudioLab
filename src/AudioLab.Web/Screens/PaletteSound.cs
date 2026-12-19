using AudioLab.Core.Model;

namespace AudioLab.Web.Screens;

/// <summary>A palette keeps the exact text and seed sent to the model beside the actual stored sound.</summary>
internal sealed record PaletteSound(GenerateSound Request, MediaSummary File)
{
    internal GenerateSound Variation()
    {
        int seed;
        do
        {
            seed = Random.Shared.Next();
        }
        while (seed == Request.Seed);
        // The pipeline truncates seconds to frames. A decoded frame count can round just below its own integer.
        double frames = File.Duration * File.SampleRate;
        double duration = frames < Math.Round(frames) ? Math.BitIncrement(File.Duration) : File.Duration;
        return Request with { Seed = seed, Duration = duration };
    }

    // No id from the project is used. The audition engine constructs its own single-hit pattern.
    internal BeatLane Preview => new()
    {
        Id = BeatLaneId.From("bln_palette"),
        Name = "Sound preview",
        Gain = 1,
        Media = MediaId.From(File.Id),
        Steps = [true],
    };
}
