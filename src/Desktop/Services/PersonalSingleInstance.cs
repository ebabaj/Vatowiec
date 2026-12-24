using System.Runtime.InteropServices;

namespace Vatowiec.Desktop.Services;

public sealed class PersonalSingleInstance : IDisposable
{
    // Zdarzenie jest w przestrzeni nazw sesji Windows: budzi tylko program tego samego zalogowanego użytkownika.
    private const string SignalName = @"Local\Vatowiec.PersonalClient.Open";
    private readonly FileStream gate;
    private readonly EventWaitHandle signal;
    private readonly RegisteredWaitHandle wait;
    // Program uruchomiono ponownie (ADR-093); wywoływane poza wątkiem okien.
    public event Action? Awakened;
    private PersonalSingleInstance(FileStream gate, string signalName)
    {
        this.gate = gate;
        signal = new(false, EventResetMode.AutoReset, signalName);
        wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Awakened?.Invoke(), null, Timeout.Infinite, executeOnlyOnce: false);
    }
    public static PersonalSingleInstance? TryAcquire(string signalName = SignalName)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec");
        Directory.CreateDirectory(directory);
        try { return new(new FileStream(Path.Combine(directory, "personal-client.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None), signalName); }
        catch (IOException) { return null; } // Windows releases the handle after a crash; the file is not a stale lock.
    }

    /// <summary>Prosi działający program o nowe okno. Fałsz — żaden program nie działa i trzeba uruchomić własny.</summary>
    public static bool Awaken(string signalName = SignalName)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            if (!EventWaitHandle.TryOpenExisting(signalName, out var running)) return false;
            using (running)
            {
                // Windows pozwala wyjść na wierzch tylko programowi uruchomionemu przez użytkownika — przekazujemy to prawo działającemu.
                AllowSetForegroundWindow(-1);
                return running.Set();
            }
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    public void Dispose() { wait.Unregister(null); signal.Dispose(); gate.Dispose(); }
}
