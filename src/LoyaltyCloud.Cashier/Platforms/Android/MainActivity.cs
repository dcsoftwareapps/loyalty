using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Graphics.Drawables;
using AndroidX.Core.View;

namespace LoyaltyCloud.Cashier;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        if (Window is not { } window) return;

        window.SetBackgroundDrawable(new ColorDrawable(Android.Graphics.Color.Rgb(247, 243, 239)));
        if (WindowCompat.GetInsetsController(window, window.DecorView) is not { } bars) return;
        bars.AppearanceLightStatusBars = true;
        bars.AppearanceLightNavigationBars = true;
    }
}
