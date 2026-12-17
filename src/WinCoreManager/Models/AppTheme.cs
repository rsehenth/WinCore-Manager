namespace WinCoreManager.Models;

/// <summary>Skins do WinCore Manager. Afetam apenas o aplicativo, nunca o tema do Windows.</summary>
public enum AppTheme
{
    Dark,
    Light,
    FullBlack,
    FullWhite,
}

internal static class AppThemes
{
    public static bool IsDark(this AppTheme theme) => theme is AppTheme.Dark or AppTheme.FullBlack;

    /// <summary>A skin oposta da mesma família, para o botão sol/lua do widget.</summary>
    public static AppTheme Counterpart(this AppTheme theme) => theme switch
    {
        AppTheme.Dark => AppTheme.Light,
        AppTheme.Light => AppTheme.Dark,
        AppTheme.FullBlack => AppTheme.FullWhite,
        _ => AppTheme.FullBlack,
    };
}
