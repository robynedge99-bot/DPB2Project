using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Dpb2Supervisor.App.Services;
using Microsoft.Extensions.Hosting;

namespace Dpb2Supervisor.App.Tray;

public sealed class TrayIconHost : IDisposable
{
    private readonly SupervisorHostedService _supervisor;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly int _port;
    private Thread? _staThread;
    private NotifyIcon? _notifyIcon;

    public TrayIconHost(SupervisorHostedService supervisor, IHostApplicationLifetime lifetime, int port)
    {
        _supervisor = supervisor;
        _lifetime = lifetime;
        _port = port;
    }

    public void Start()
    {
        _staThread = new Thread(() =>
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Open Dashboard", null, (_, _) => OpenDashboard());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Start Bot", null, (_, _) => _ = _supervisor.ExecuteControlAsync("start"));
            menu.Items.Add("Stop Bot (Pause)", null, (_, _) => _ = _supervisor.ExecuteControlAsync("stop"));
            menu.Items.Add("Restart DPB2", null, (_, _) => _ = _supervisor.ExecuteControlAsync("restart-dpb2"));
            menu.Items.Add("Restart PoE2 + DPB2", null, (_, _) => _ = _supervisor.ExecuteControlAsync("restart-all"));
            menu.Items.Add("Resume Auto-Healing", null, (_, _) => _ = _supervisor.ExecuteControlAsync("resume"));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit Supervisor", null, (_, _) =>
            {
                Application.ExitThread();
                _lifetime.StopApplication();
            });

            _notifyIcon = new NotifyIcon
            {
                Icon = LoadAppIcon(),
                Text = "DPB2 Autonomous Supervisor",
                ContextMenuStrip = menu,
                Visible = true
            };
            _notifyIcon.DoubleClick += (_, _) => OpenDashboard();
            OpenDashboard();

            Application.Run();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        });

        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.IsBackground = true;
        _staThread.Start();
    }

    private void OpenDashboard()
    {
        try
        {
            Process.Start(new ProcessStartInfo($"http://localhost:{_port}") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            string icoPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "supervisor.ico");
            if (System.IO.File.Exists(icoPath))
            {
                return new Icon(icoPath);
            }

            if (!string.IsNullOrEmpty(Application.ExecutablePath))
            {
                var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null)
                {
                    return exeIcon;
                }
            }
        }
        catch
        {
        }

        return SystemIcons.Application;
    }

    public void Dispose()
    {
        try
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
        }
        catch
        {
        }
    }
}
