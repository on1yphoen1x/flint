using System;
using System.Linq;
using Forms = System.Windows.Forms;

namespace Flint.Core;

public static class ScreenPlacement
{
    public static Forms.Screen Resolve(AppSettings settings)
    {
        switch (settings.Monitor)
        {
            case MonitorChoice.FollowMouse:
                return Forms.Screen.FromPoint(Forms.Cursor.Position);
            case MonitorChoice.Specific:
                var match = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.MonitorDevice);
                return match ?? Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
            default:
                return Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
        }
    }

    public static string Describe(Forms.Screen screen, int index)
    {
        var name = $"Display {index + 1} ({screen.Bounds.Width} x {screen.Bounds.Height})";
        return screen.Primary ? name + ", main" : name;
    }
}
