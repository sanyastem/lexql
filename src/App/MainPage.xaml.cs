namespace Lexql.App;

public partial class MainPage : ContentPage
{
	public MainPage()
	{
		InitializeComponent();
#if WINDOWS
		blazorWebView.BlazorWebViewInitialized += static (_, e) =>
			e.WebView.DefaultBackgroundColor = Windows.UI.Color.FromArgb(0xFF, 0x1B, 0x1D, 0x23);
#endif
	}
}
