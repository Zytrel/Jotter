using System.Diagnostics;
using Jotter.Core;

namespace Jotter.App;

/// <summary>Windows: the Inno Setup installer from the release runs silently and restarts Jotter afterwards.</summary>
sealed class InnoSetupInstaller : IUpdateInstaller
{
    public System.Text.RegularExpressions.Regex AssetName => UpdateChecker.WindowsInstallerName;

    public void Start(string path)
        => Process.Start(new ProcessStartInfo(path, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RESTARTJOTTER") { UseShellExecute = true });
}
