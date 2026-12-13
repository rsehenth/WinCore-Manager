using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace WinCoreManager.Services.Sounds;

/// <summary>WPF MediaPlayer: asynchronous MP3 playback at the Windows volume, with no helper process.</summary>
internal sealed class MediaPlayerPlayback : ISoundPlayback
{
    private MediaPlayer? _player;
    private bool _playing;

    public bool IsPlaying => _playing;
    public event Action? Finished;

    public void Play(string filePath)
    {
        Stop();
        var player = new MediaPlayer();
        player.MediaEnded += OnFinished;
        player.MediaFailed += OnFinished;
        _player = player;
        _playing = true;
        try
        {
            player.Open(new Uri(filePath, UriKind.Absolute));
            player.Play();
        }
        catch
        {
            Stop();
            throw;
        }
    }

    private void OnFinished(object? sender, EventArgs e)
    {
        Stop();
        Finished?.Invoke();
    }

    public void Stop()
    {
        var player = _player;
        _player = null;
        _playing = false;
        if (player is null) return;
        try
        {
            player.MediaEnded -= OnFinished;
            player.MediaFailed -= OnFinished;
            try { player.Stop(); }
            finally { player.Close(); }
        }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        {
            // A vanished audio endpoint is not an application error.
        }
    }

    public void Dispose() => Stop();
}

/// <summary>Reads the two embedded clips and hands MediaPlayer a local file it owns.</summary>
internal sealed class EmbeddedSoundLibrary : ISoundClipLibrary, IDisposable
{
    private readonly Assembly _assembly;
    private readonly string _directory;
    private readonly Lock _gate = new();
    private bool _disposed;

    public EmbeddedSoundLibrary()
        : this(typeof(EmbeddedSoundLibrary).Assembly, Path.Combine(Path.GetTempPath(), "WinCoreManager.Sounds." + Guid.NewGuid().ToString("N")))
    {
    }

    internal EmbeddedSoundLibrary(Assembly assembly, string directory)
    {
        _assembly = assembly;
        _directory = directory;
    }

    public string Materialize(SoundClip clip)
    {
        var (resource, fileName) = Descriptor(clip);
        var target = Path.Combine(_directory, fileName);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (File.Exists(target) && new FileInfo(target).Length > 0) return target;
            using var source = _assembly.GetManifestResourceStream(resource) ??
                throw new InvalidDataException("Missing embedded sound: " + resource);
            Directory.CreateDirectory(_directory);
            var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Create(temporary)) source.CopyTo(output);
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            return target;
        }
    }

    internal static (string Resource, string FileName) Descriptor(SoundClip clip) => clip switch
    {
        SoundClip.Startup => ("WinCoreManager.Sounds.bootstart.mp3", "bootstart.mp3"),
        _ => ("WinCoreManager.Sounds.success.mp3", "success.mp3"),
    };

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                foreach (var clip in new[] { SoundClip.Startup, SoundClip.Completion })
                    File.Delete(Path.Combine(_directory, Descriptor(clip).FileName));
                if (Directory.Exists(_directory)) Directory.Delete(_directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The player or antivirus can still hold a file during shutdown.
            }
        }
    }
}
