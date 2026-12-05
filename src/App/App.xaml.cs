using Lexql.App.Services;

namespace Lexql.App;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new MainPage()) { Title = "Lexql" };
		window.Destroying += OnWindowDestroying;
		return window;
	}

	private void OnWindowDestroying(object? sender, EventArgs e)
	{
		try
		{
			if (Handler?.MauiContext?.Services.GetService(typeof(WorkspaceState)) is WorkspaceState workspace)
			{
				workspace.PersistSession();
			}
		}
		catch
		{
		}
	}
}
