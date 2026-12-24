using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless;

namespace DanStore.UiTests;

internal static class Pictures
{
    /// <summary>
    /// Saves a picture of the window. The picture is held until it's written: saving reads
    /// straight from its memory, so with nothing holding it (CaptureRenderedFrame()?.Save(…))
    /// a clean-up in the middle frees that memory, and the whole test run crashes
    /// ("Test host process crashed", with no failed test).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SavePicture(this TopLevel window, string file)
    {
        using var picture = window.CaptureRenderedFrame();
        picture?.Save(file);
    }
}
