using System.Text;

namespace EQLogParser;

/// <summary>Staging owns the temporary path; only Publish can replace the previous report.</summary>
internal sealed class RaidReportFile : IDisposable
{
  private readonly string _target;
  private readonly string _temporary;
  private bool _ready;
  private bool _ownsTemporary;

  internal RaidReportFile(string target)
  {
    _target = target;
    _temporary = target + "." + Guid.NewGuid().ToString("N") + ".eqlogtmp";
  }

  public void Dispose()
  {
    if (_ownsTemporary) File.Delete(_temporary);
  }

  internal void Write(Action<TextWriter> render, CancellationToken stop)
  {
    _ready = false;
    stop.ThrowIfCancellationRequested();
    using (var stream = new FileStream(_temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
    {
      _ownsTemporary = true;
      using var writer = new StreamWriter(stream, new UTF8Encoding(false));
      render(writer);
    }

    stop.ThrowIfCancellationRequested();
    _ready = true;
  }

  internal void Publish(CancellationToken stop)
  {
    stop.ThrowIfCancellationRequested();
    if (!_ready) throw new InvalidOperationException("The raid report has not been written completely.");
    File.Move(_temporary, _target, overwrite: true);
    _ready = false;
    _ownsTemporary = false;
  }
}
