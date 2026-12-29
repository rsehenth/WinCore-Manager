namespace WinCoreManager.Models;

/// <summary>Skins do WinCore Manager. Afetam apenas o aplicativo, nunca o tema do Windows.</summary>
public enum AppTheme
{
    Dark,
    Light,
    FullWhite,
}

internal static class AppThemes
{
    public static bool IsDark(this AppTheme theme) => theme is AppTheme.Dark;

    /// <summary>A skin oposta, para o botão sol/lua do widget.</summary>
    public static AppTheme Counterpart(this AppTheme theme) => theme.IsDark() ? AppTheme.Light : AppTheme.Dark;
}
