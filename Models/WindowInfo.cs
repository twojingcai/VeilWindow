namespace VeilWindow.Models;

public sealed class WindowInfo
{
    public IntPtr Handle { get; set; }
    public uint Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public bool Visible { get; set; }
    public bool Minimized { get; set; }
}
