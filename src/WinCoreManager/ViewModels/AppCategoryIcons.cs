using System.Windows.Media;
using WinCoreManager.Models;

namespace WinCoreManager.ViewModels;

// Original outline symbols; they identify categories and do not represent product logos.
internal static class AppCategoryIcons
{
    private static readonly IReadOnlyDictionary<AppCategory, Geometry> Icons = new Dictionary<AppCategory, string>
    {
        [AppCategory.All] = "M4,4 L10,4 10,10 4,10 Z M14,4 L20,4 20,10 14,10 Z M4,14 L10,14 10,20 4,20 Z M14,14 L20,14 20,20 14,20 Z",
        [AppCategory.Browser] = "M12,3 A9,9 0 1 1 12,21 A9,9 0 1 1 12,3 M3,12 L21,12 M12,3 C7,8 7,16 12,21 M12,3 C17,8 17,16 12,21",
        [AppCategory.Communication] = "M4,5 L20,5 20,16 12,16 8,20 8,16 4,16 Z M7,9 L17,9 M7,12 L14,12",
        [AppCategory.Media] = "M4,6 L14,6 14,18 4,18 Z M14,10 L20,7 20,17 14,14 Z M8,9 L8,15 12,12 Z",
        [AppCategory.Design] = "M5,18 L7,13 16,4 20,8 11,17 Z M5,18 L4,20 7,19 M14,6 L18,10 M4,21 L20,21",
        [AppCategory.Games] = "M7,8 C4,8 3,11 3,16 C3,19 5,20 7,18 L9,16 15,16 17,18 C19,20 21,19 21,16 C21,11 20,8 17,8 Z M7,10 L7,14 M5,12 L9,12 M16,11 L16.1,11 M19,13 L19.1,13",
        [AppCategory.Development] = "M9,6 L4,12 9,18 M15,6 L20,12 15,18 M13,4 L11,20",
        [AppCategory.Ide] = "M4,5 L20,5 20,19 4,19 Z M4,9 L20,9 M7,12 L10,14 7,16 M12,16 L17,16",
        [AppCategory.Utilities] = "M5,5 L19,5 19,20 5,20 Z M8,5 L8,9 16,9 16,5 M9,13 L15,13 M9,16 L15,16",
        [AppCategory.Productivity] = "M6,3 L15,3 19,7 19,21 6,21 Z M15,3 L15,7 19,7 M9,11 L16,11 M9,15 L16,15 M9,18 L14,18",
        [AppCategory.Security] = "M12,3 L20,6 20,11 C20,16 17,19 12,21 C7,19 4,16 4,11 L4,6 Z M8,12 L11,15 16,9",
        [AppCategory.System] = "M4,5 L20,5 20,17 4,17 Z M8,21 L16,21 M12,17 L12,21 M7,9 L10,9 M7,12 L14,12",
        [AppCategory.Drivers] = "M8,4 L16,4 16,8 20,8 20,16 16,16 16,20 8,20 8,16 4,16 4,8 8,8 Z M9,9 L15,9 15,15 9,15 Z",
        [AppCategory.Hardware] = "M9,4 L9,8 M15,4 L15,8 M9,16 L9,20 M15,16 L15,20 M4,9 L8,9 M4,15 L8,15 M16,9 L20,9 M16,15 L20,15 M8,8 L16,8 16,16 8,16 Z M11,11 L13,11 13,13 11,13 Z"
    }.ToDictionary(pair => pair.Key, pair =>
    {
        var geometry = Geometry.Parse(pair.Value);
        geometry.Freeze();
        return geometry;
    });

    internal static Geometry For(AppCategory category) => Icons.GetValueOrDefault(category) ?? Icons[AppCategory.All];
}
