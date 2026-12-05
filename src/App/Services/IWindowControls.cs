namespace Lexql.App.Services;

public interface IWindowControls
{
    bool Supported { get; }

    void Minimize();

    void ToggleMaximize();

    void Close();

    void BeginDrag();

    void EndDrag();
}

public sealed class NoopWindowControls : IWindowControls
{
    public bool Supported => false;

    public void Minimize()
    {
    }

    public void ToggleMaximize()
    {
    }

    public void Close()
    {
    }

    public void BeginDrag()
    {
    }

    public void EndDrag()
    {
    }
}
