using System.Windows.Media;

namespace LocalCompare.Desktop.Controls;

internal static class SessionIcons
{
    public static Geometry Get(SessionType type)
    {
        var icon = Geometry.Parse(type switch
        {
            SessionType.FolderCompare => "M2,7 L2,4 9,4 12,7 22,7 22,20 2,20 Z M2,9 L22,9 M8,14 L16,14 M13,11 L16,14 13,17",
            SessionType.TextCompare => "M4,2 H15 L20,7 V22 H4 Z M14,2 V8 H20 M8,11 H16 M8,15 H14 M8,19 H16",
            SessionType.TextMerge => "M5,18 V14 Q5,10 9,10 H15 Q19,10 19,14 V18 M12,10 V2 M8,6 L12,2 16,6 M2,19 H8 V23 H2 Z M16,19 H22 V23 H16 Z",
            SessionType.TableCompare => "M2,3 H22 V21 H2 Z M2,9 H22 M2,15 H22 M9,3 V21 M16,9 V21",
            SessionType.HexCompare => "M12,1 L22,7 V17 L12,23 2,17 V7 Z M7,9 V15 H11 V9 Z M14,10 L16,9 V15 M14,15 H18",
            SessionType.ImageCompare => "M2,3 H22 V21 H2 Z M2,17 L9,10 15,16 18,13 22,17 M18,8 A2,2 0 1 1 14,8 A2,2 0 1 1 18,8",
            _ => "M1,11 L12,2 23,11 M4,9 V21 H10 V14 H14 V21 H20 V9"
        });
        icon.Freeze();
        return icon;
    }
}
