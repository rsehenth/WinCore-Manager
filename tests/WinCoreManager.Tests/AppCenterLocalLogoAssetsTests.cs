using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed partial class AppCenterIconSourcesTests
{
    [Fact]
    public Task Compiled_logos_load_from_the_assembly_and_resolve_without_network_cache_or_installation() =>
        WpfTestThread.Run(async () =>
        {
            var model = new EssentialsViewModel(new EssentialNavigation(_ => false));
            var bundledCount = 0;
            foreach (var app in EssentialAppCatalog.Apps)
            {
                var art = EssentialApp.BundledArt(app.Id);
                if (art is null) continue;
                bundledCount++;
                Assert.IsType<BitmapImage>(art);
                Assert.Same(art, await model.LoadAppIconAsync(app.Id, default));
                Assert.True(await Task.Run(() => EssentialApp.BundledArt(app.Id) is { IsFrozen: true }), app.Id);
            }
            Assert.True(bundledCount > 0);
        });
}
