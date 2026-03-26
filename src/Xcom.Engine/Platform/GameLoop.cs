using System.Diagnostics;

namespace Xcom.Engine.Platform;

/// <summary>
/// Fixed-timestep game loop with render interpolation.
/// Update runs at a fixed 60 Hz; render runs as fast as possible (vsync-limited).
/// </summary>
public sealed class GameLoop
{
    private const double FixedStep    = 1.0 / 60.0;   // 16.667 ms
    private const double MaxDeltaTime = 0.25;          // clamp spiral-of-death

    private readonly Win32Window _window;

    public GameLoop(Win32Window window)
    {
        _window = window;
    }

    /// <summary>
    /// Start the loop. Blocks until the window is closed.
    /// </summary>
    /// <param name="update">Called at fixed 60 Hz with delta = FixedStep.</param>
    /// <param name="render">Called as fast as possible with interpolation alpha in [0,1].</param>
    public void Run(Action<float> update, Action<float> render)
    {
        var stopwatch    = Stopwatch.StartNew();
        double prevTime  = stopwatch.Elapsed.TotalSeconds;
        double accumulator = 0.0;

        while (!_window.ShouldClose)
        {
            double now   = stopwatch.Elapsed.TotalSeconds;
            double delta = now - prevTime;
            prevTime     = now;

            if (delta > MaxDeltaTime)
                delta = MaxDeltaTime;

            _window.PollEvents();

            accumulator += delta;

            while (accumulator >= FixedStep)
            {
                update((float)FixedStep);
                accumulator -= FixedStep;
            }

            float alpha = (float)(accumulator / FixedStep);
            render(alpha);
        }
    }
}
