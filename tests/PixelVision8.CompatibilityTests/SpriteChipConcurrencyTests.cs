#nullable enable
using PixelVision8.Player;
using PixelVision8.Runner;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Engines must load and look up sprites safely on different threads; kept outside the non-parallel collections.
public class SpriteChipConcurrencyTests
{
    private const int Threads = 8;

    private static PixelVision NewSpriteEngine()
    {
        var engine = new PixelVision(new[] { typeof(ColorChip).FullName, typeof(SpriteChip).FullName });
        engine.ActivateChip("GameChip", new GameChip());
        return engine;
    }

    // Starts every thread at once and collects what they throw.
    private static List<string> RunTogether(Action<int> body)
    {
        var failures = new List<string>();
        using var start = new Barrier(Threads);
        var threads = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                body(t);
            }
            catch (Exception e)
            {
                lock (failures) failures.Add($"thread {t}: {e.GetType().Name}: {e.Message}");
            }
        })).ToList();

        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        return failures;
    }

    [Fact]
    public void FindSpriteReturnsTheRightIdWhileOtherEnginesLookUpSpritesOnOtherThreads()
    {
        const int iterations = 20000;

        var failures = RunTogether(t =>
        {
            var engine = NewSpriteEngine();
            var sprites = engine.SpriteChip;

            // Different digit counts per thread so cache strings differ in length too.
            var pixels = Enumerable.Range(0, Constants.SpriteSize * Constants.SpriteSize)
                .Select(i => (i + t) % 3 == 0 ? -1 : t * 100 + i % 16).ToArray();
            var id = 10 + t;
            sprites.UpdateSpriteAt(id, pixels);

            for (var i = 0; i < iterations; i++)
            {
                var found = sprites.FindSprite(pixels);
                if (found != id)
                    throw new InvalidOperationException($"iteration {i}: FindSprite returned {found}, expected {id}");
            }
        });

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void ErrorScreenEnginesLoadTheDefaultFontsIdenticallyOnParallelThreads()
    {
        var fonts = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "App", "Fonts"), "*.font.png");
        Assert.NotEmpty(fonts);

        var expected = Utilities.GetPixels(ErrorScreenChip.CreateEngine("boom", "hint", fonts).SpriteChip.PixelData);

        var failures = RunTogether(t =>
        {
            for (var round = 0; round < 6; round++)
            {
                var engine = ErrorScreenChip.CreateEngine("boom", "hint", fonts);
                var actual = Utilities.GetPixels(engine.SpriteChip.PixelData);
                if (!expected.SequenceEqual(actual))
                    throw new InvalidOperationException($"round {round}: sprite memory differs from a single-threaded load");
            }
        });

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
