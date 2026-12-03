using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Components;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class AppCenterCategoryIconsTests
{
    [Fact]
    public void Every_category_has_a_frozen_nonempty_vector()
    {
        foreach (var category in Enum.GetValues<AppCategory>())
        {
            var geometry = AppCategoryIcons.For(category);
            Assert.True(geometry.IsFrozen, category.ToString());
            Assert.False(geometry.Bounds.IsEmpty, category.ToString());
        }
        Assert.NotSame(AppCategoryIcons.For(AppCategory.Browser), AppCategoryIcons.For(AppCategory.Games));
    }

    [Fact]
    public Task Vector_is_shown_only_when_no_product_icon_is_available() => WpfTestThread.Run(() =>
    {
        var icon = new AppIcon { Title = "Browser", FallbackGeometry = AppCategoryIcons.For(AppCategory.Browser) };
        var path = Assert.IsType<System.Windows.Shapes.Path>(icon.FindName("CategoryIcon"));
        var monogram = Assert.IsType<TextBlock>(icon.FindName("Monogram"));
        Assert.Equal(Visibility.Visible, path.Visibility);
        Assert.Empty(monogram.Text);
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        icon.Source = bitmap;
        Assert.Equal(Visibility.Collapsed, path.Visibility);
        icon.Source = null;
        Assert.Equal(Visibility.Visible, path.Visibility);
        return Task.CompletedTask;
    });
}
