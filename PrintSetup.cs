using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("YanCommerce Print Setup")]
[assembly: AssemblyProduct("YanCommerce Print Setup")]
[assembly: AssemblyCompany("YanTechnologies")]
[assembly: AssemblyCopyright("Copyright 2026 YanTechnologies")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0-rc.1")]

internal sealed class PrintSetup : Form
{
    const string Title = "YanCommerce Print Setup";
    const string Prepare = "--prepare";
    readonly Label message = new Label { Dock = DockStyle.Fill };
    readonly Button next = new Button { AutoSize = true, Text = "Configurer", MinimumSize = new Size(148, 44) };
    bool done;

    static bool Administrator()
    {
        return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static QzSetup OnThisComputer()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var folder = Path.Combine(root, "QZ Tray");
        if (!Environment.Is64BitProcess || String.IsNullOrEmpty(root) ||
            (x86 != root && Directory.Exists(Path.Combine(x86, "QZ Tray"))))
            throw new InvalidOperationException(QzSetup.Incomplete);
        // Do not install a second copy over a custom path or a partial uninstall.
        using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\QZ Tray"))
        {
            if (key != null)
            {
                var path = Convert.ToString(key.GetValue("UninstallString")).Trim('"');
                if (!Directory.Exists(folder) || !String.Equals(path, Path.Combine(folder, "uninstall.exe"), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(QzSetup.Incomplete);
            }
        }
        return new QzSetup(folder,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "qz"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "qz"));
    }

    static void Run(string program, string args)
    {
        using (var child = Process.Start(new ProcessStartInfo(program, args) {
            WorkingDirectory = Path.GetDirectoryName(program), UseShellExecute = false, CreateNoWindow = true
        }))
        {
            if (!child.WaitForExit(600000))
                throw new InvalidOperationException("QZ Tray ne répond pas. Vérifiez son état avant de réessayer.");
            if (child.ExitCode != 0)
                throw new InvalidOperationException("QZ Tray a interrompu la configuration. Code " + child.ExitCode + ".");
        }
    }

    static bool TrayOpen(QzSetup setup)
    {
        // The Windows launcher may hand off to the bundled Java process.
        foreach (var name in new[] { "qz-tray", "qz-tray-console", "javaw", "java" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in processes)
                {
                    if (name.StartsWith("qz-")) return true;
                    try
                    {
                        if (String.Equals(Path.GetDirectoryName(process.MainModule.FileName),
                            Path.GetDirectoryName(setup.Java), StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch (Win32Exception) { } // Another account's JVM may be inaccessible.
                    catch (InvalidOperationException) { } // Process already exited.
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        return false;
    }

    static string Explain(Exception e)
    {
        if (e is InvalidOperationException || e is InvalidDataException) return e.Message;
        var windows = e as Win32Exception;
        if (windows != null && windows.NativeErrorCode == 1223) return "Autorisation annulée. Vous pouvez réessayer ou fermer cet assistant.";
        if (e is System.Net.WebException) return "Impossible de télécharger QZ Tray. Vérifiez votre connexion Internet.";
        return "Configuration interrompue. " + e.Message;
    }

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        try
        {
            if (args.Length == 1 && args[0] == Prepare && Administrator())
            {
                var setup = OnThisComputer();
                setup.PrepareMachine(() => setup.Install(
                    Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"), Run));
                return 0;
            }
            if (args.Length != 0 || Administrator())
                throw new InvalidOperationException("Ouvrez l’assistant normalement depuis votre compte Windows, sans choisir « Exécuter en tant qu’administrateur ».");
            Application.Run(new PrintSetup());
            return 0;
        }
        catch (Exception e)
        {
            MessageBox.Show(Explain(e), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    PrintSetup()
    {
        Text = Title;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 11);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(38, 35, 44);
        ClientSize = new Size(540, 320);
        Padding = new Padding(26);
        MinimumSize = Size;
        var header = new Label { Text = "Imprimer sans confirmation", Dock = DockStyle.Top,
            Height = 50, Font = new Font(Font.FontFamily, 16, FontStyle.Bold) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 56 };
        next.FlatStyle = FlatStyle.Flat;
        next.ForeColor = Color.White;
        next.BackColor = Color.FromArgb(104, 40, 181);
        next.Click += Configure;
        actions.Controls.Add(next);
        Controls.Add(message);
        Controls.Add(header);
        Controls.Add(actions);
        FormClosing += (sender, e) => { if (!next.Enabled && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        message.Text = "Cet assistant installe QZ Tray si nécessaire et ajoute le certificat YanCommerce à QZ Tray sur ce PC. Windows peut demander l’accord d’un administrateur.\r\n\r\nLes demandes signées par YanCommerce seront autorisées pour votre compte Windows. Aucun ticket ne sera imprimé pendant la configuration.";
    }

    async void Configure(object sender, EventArgs e)
    {
        if (done) { Close(); return; }
        next.Enabled = false;
        next.Text = "Réessayer";
        try
        {
            var setup = OnThisComputer();
            var state = setup.Inspect();
            if (state == QzSetup.State.Missing || state == QzSetup.State.NeedsTrust)
            {
                if (state == QzSetup.State.Missing && TrayOpen(setup)) throw new InvalidOperationException(QzSetup.Incomplete);
                message.Text = state == QzSetup.State.Missing
                    ? "Acceptez la demande de Windows. Le téléchargement de QZ Tray (environ 140 Mo) et son installation peuvent prendre quelques minutes."
                    : "Acceptez la demande de Windows pour ajouter le certificat YanCommerce à QZ Tray.";
                using (var elevated = Process.Start(new ProcessStartInfo(Application.ExecutablePath, Prepare)
                    { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory }))
                {
                    await Task.Run(() => elevated.WaitForExit());
                    if (elevated.ExitCode != 0)
                    {
                        message.Text = "Configuration interrompue. Consultez le message de Windows avant de réessayer.";
                        return;
                    }
                }
            }
            message.Text = "Vérification de l’autorisation dans QZ Tray…";
            await Task.Run(() => setup.AllowUser(Run));
            // QZ reads override.crt at startup. Never terminate a running till process.
            if (TrayOpen(setup))
            {
                message.Text = "Terminez les impressions en cours. Faites un clic droit sur l’icône QZ Tray près de l’heure et choisissez « Exit » (Quitter).\r\n\r\nCliquez ensuite sur Continuer pour rouvrir QZ Tray avec le certificat.";
                next.Text = "Continuer";
                return;
            }
            using (Process.Start(new ProcessStartInfo(setup.Tray) {
                UseShellExecute = false, WorkingDirectory = setup.Folder
            })) { }
            message.Text = "Autorisation enregistrée. Revenez dans YanCommerce et cliquez sur « Rechercher les imprimantes ».\r\n\r\nChoisissez votre imprimante, vérifiez la largeur du papier et cliquez sur « Tester l’impression ». Vérifiez le ticket avant d’enregistrer.";
            next.Text = "Terminer";
            done = true;
        }
        catch (Exception error) { message.Text = Explain(error); }
        finally { next.Enabled = true; }
    }
}
