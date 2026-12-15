using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class QzSetup
{
    internal const string CertificateHash = "E5748515CDFAC1230C67B594F5CFF135DC151AEED6E0AA8F130A3D8C5D6BD7F7";
    internal const string Conflict = "QZ Tray utilise déjà une configuration personnalisée. Contactez votre administrateur pour la conserver.";
    internal const string Blocked = "YanCommerce est bloqué dans QZ Tray. Demandez à votre administrateur de vérifier la liste des sites bloqués.";
    internal const string Incomplete = "Installation de QZ Tray non reconnue. Vérifiez le dossier d’installation avec votre administrateur.";
    internal readonly string Folder, Tray, ConsoleExe, Override, Java, Jar;
    private readonly string[] dataFolders;
    private readonly string pem, thumbprint;

    internal QzSetup(string folder, params string[] data)
    {
        Folder = folder;
        dataFolders = data;
        Tray = Path.Combine(folder, "qz-tray.exe");
        ConsoleExe = Path.Combine(folder, "qz-tray-console.exe");
        Java = Path.Combine(folder, "runtime", "bin", "java.exe");
        Jar = Path.Combine(folder, "qz-tray.jar");
        Override = Path.Combine(folder, "override.crt");
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("YanCommerce.crt"))
        using (var reader = new StreamReader(stream))
            pem = reader.ReadToEnd();
        using (var cert = new X509Certificate2(Encoding.ASCII.GetBytes(pem)))
        using (var bytes = new MemoryStream(cert.RawData))
        {
            Verify(bytes, CertificateHash);
            if (DateTime.Now < cert.NotBefore || DateTime.Now >= cert.NotAfter)
                throw new InvalidOperationException("Vérifiez la date de cet ordinateur et la validité du certificat YanCommerce.");
            // QZ uses this identifier in its own lists. Integrity checks use SHA-256.
            thumbprint = cert.Thumbprint;
        }
    }

    internal static void Verify(Stream input, string expected)
    {
        using (var hash = SHA256.Create())
            if (BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "") != expected)
                throw new InvalidDataException("La vérification du fichier a échoué. Installation interrompue.");
    }

    internal static string Package(string architecture, out string hash)
    {
        const string prefix = "https://github.com/qzind/tray/releases/download/v2.3.0/qz-tray-2.3.0%2B1-";
        switch (architecture)
        {
            case "AMD64":
                hash = "01A8AE33DA31C78F386EF8335024723F2DD2CB7D8BC44CE33079BF6BC0360011";
                return prefix + "x86_64.exe";
            case "ARM64":
                hash = "76CE2E492779589E2A61697344BA0B871EC8EC67942C9E08C5A1C9D90F5119C5";
                return prefix + "arm64.exe";
            default:
                throw new InvalidOperationException("Cet assistant nécessite Windows x64 ou ARM64.");
        }
    }

    // Only the elevated process downloads and runs the pinned installer, in Program Files.
    internal void Install(string architecture, Action<string, string> run)
    {
        string hash;
        var url = Package(architecture, out hash);
        var stage = Path.Combine(Path.GetDirectoryName(Folder), "YanCommerce-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var exe = Path.Combine(stage, "qz-setup.exe");
        try
        {
            // Standalone Framework executables can inherit pre-TLS 1.2 defaults.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            using (var client = new WebClient())
                client.DownloadFile(url, exe);
            using (var file = File.OpenRead(exe))
            {
                Verify(file, hash);
                run(exe, "/S");
            }
        }
        finally
        {
            File.Delete(exe);
            Directory.Delete(stage);
        }
    }

    private static bool Exists(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(Conflict);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private bool Listed(string name)
    {
        foreach (var dir in dataFolders)
        {
            var file = Path.Combine(dir, name + ".dat");
            if (!Exists(file)) continue;
            foreach (var line in File.ReadLines(file))
            {
                var fields = line.Split('\t');
                if (!string.Equals(fields[0].Trim(), thumbprint, StringComparison.OrdinalIgnoreCase)) continue;
                if (name == "blocked") return true;
                if (fields.Length != 6 || fields[5].Trim() != "true")
                    throw new InvalidOperationException(Conflict);
                return true;
            }
        }
        return false;
    }

    internal enum State { Missing, NeedsTrust, NeedsAllow, Ready }

    internal State Inspect()
    {
        if (Listed("blocked")) throw new InvalidOperationException(Blocked);
        if (!Exists(Folder)) return State.Missing;
        if (!Exists(Tray) || !Exists(ConsoleExe) || !Exists(Jar))
            throw new InvalidOperationException(Incomplete);
        var properties = Path.Combine(Folder, "qz-tray.properties");
        if (Exists(properties) && File.ReadLines(properties).Any(line =>
            Regex.IsMatch(line, @"^\s*(authcert\.override|trustedRootCert)(?:\s|=|:|$)", RegexOptions.IgnoreCase)))
            throw new InvalidOperationException(Conflict);
        if (!Exists(Override)) return State.NeedsTrust;
        if (File.ReadAllText(Override).Replace("\r", "").Trim() != pem.Replace("\r", "").Trim())
            throw new InvalidOperationException(Conflict);
        return Listed("allowed") ? State.Ready : State.NeedsAllow;
    }

    internal void PrepareMachine(Action install)
    {
        if (Inspect() == State.Missing) install();
        var state = Inspect();
        if (state == State.Missing) throw new InvalidOperationException(Incomplete);
        if (state != State.NeedsTrust) return;
        var temp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, pem, Encoding.ASCII);
            File.Move(temp, Override); // Never replace another application's certificate.
        }
        finally { File.Delete(temp); }
    }

    internal void AllowUser(Action<string, string> run)
    {
        if (Inspect() == State.NeedsAllow)
        {
            // The Windows launcher can exit before Java handles --allow. Wait for
            // QZ's own runtime directly when bundled, then check the actual list.
            var args = "--allow \"" + Override + "\"";
            if (Exists(Java)) run(Java, "-jar \"" + Jar + "\" " + args);
            else run(ConsoleExe, args);
        }
        if (Inspect() != State.Ready)
            throw new InvalidOperationException("Autorisation non confirmée. Vérifiez le gestionnaire de sites de QZ Tray.");
    }
}
