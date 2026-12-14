namespace LoyaltyCloud.Cashier;

public partial class MainPage : ContentPage
{
	public MainPage()
	{
		InitializeComponent();
#if ANDROID
		SafeAreaEdges = new Microsoft.Maui.SafeAreaEdges(Microsoft.Maui.SafeAreaRegions.Container);
		BackgroundColor = Microsoft.Maui.Graphics.Color.FromArgb("#f7f3ef");
#endif
	}
}
