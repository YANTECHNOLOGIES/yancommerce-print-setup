using System;
using System.IO;

internal static class SetupTests
{
    const string Fingerprint = "8ff1466d6017682b39bcc1da4356fffca213c363";
    static int checks;
    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        Console.WriteLine("OK  " + name);
        checks++;
    }

    static void Refuses(Action action, string reason)
    {
        try { action(); }
        catch (InvalidOperationException failure) { Check(failure.Message == reason, reason); return; }
        throw new Exception("Expected refusal: " + reason);
    }

    static void Main(string[] packages)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var user = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        var shared = Directory.CreateDirectory(Path.Combine(root, "shared")).FullName;
        var setup = new QzSetup(Path.Combine(root, "QZ Tray"), user, shared);
        try
        {
            string hash;
            Check(QzSetup.Package("ARM64", out hash).EndsWith("-arm64.exe"), "ARM64 package");
            Check(QzSetup.Package("AMD64", out hash).EndsWith("-x86_64.exe"), "x64 package");
            Refuses(() => QzSetup.Package("x86", out hash), "Cet assistant nécessite Windows x64 ou ARM64.");
            try { QzSetup.Verify(new MemoryStream(new byte[8]), hash); throw new Exception("wrong hash accepted"); }
            catch (InvalidDataException) { Check(true, "corrupt download rejected"); }
            if (packages.Length == 2)
            {
                foreach (var arch in new[] { "ARM64", "AMD64" })
                {
                    QzSetup.Package(arch, out hash);
                    using (var stream = File.OpenRead(packages[arch == "ARM64" ? 0 : 1])) QzSetup.Verify(stream, hash);
                    Check(true, "verified official installer " + arch);
                }
            }

            var blocked = Path.Combine(user, "blocked.dat");
            var globalBlock = Path.Combine(shared, "blocked.dat");
            var allowed = Path.Combine(user, "allowed.dat");
            var props = Path.Combine(setup.Folder, "qz-tray.properties");
            var entry = Fingerprint + "\tYanCommerce\tYanTechnologies\t2026-11-07 12:51:13\t2036-11-04 12:51:13\ttrue\r\n";
            Action never = () => { throw new Exception("unexpected install"); };
            Check(setup.Inspect() == QzSetup.State.Missing, "fresh computer");
            File.WriteAllText(blocked, entry);
            Refuses(() => setup.PrepareMachine(never), QzSetup.Blocked);
            File.Delete(blocked);
            Refuses(() => setup.PrepareMachine(() => {}), QzSetup.Incomplete);
            setup.PrepareMachine(() => {
                Directory.CreateDirectory(setup.Folder);
                foreach (var path in new[] { setup.Tray, setup.ConsoleExe, Path.Combine(setup.Folder, "qz-tray.jar") })
                    File.WriteAllText(path, "");
            });
            Check(setup.Inspect() == QzSetup.State.NeedsAllow, "fresh install adds only the public certificate");
            var pem = File.ReadAllText(setup.Override);
            Check(pem.StartsWith("-----BEGIN CERTIFICATE-----") && !pem.Contains("PRIVATE"), "public resource");
            Refuses(() => setup.AllowUser((exe, args) => {}), "Autorisation non confirmée. Vérifiez le gestionnaire de sites de QZ Tray.");
            setup.AllowUser((exe, args) => {
                Check(exe == setup.ConsoleExe && args == "--allow \"" + setup.Override + "\"", "QZ CLI path and argument");
                File.WriteAllText(allowed, entry);
            });
            File.Delete(allowed);
            Directory.CreateDirectory(Path.GetDirectoryName(setup.Java));
            File.WriteAllText(setup.Java, "");
            setup.AllowUser((exe, args) => {
                Check(exe == setup.Java && args == "-jar \"" + setup.Jar + "\" --allow \"" + setup.Override + "\"", "bundled QZ runtime and paths with spaces");
                File.WriteAllText(allowed, entry);
            });
            setup.PrepareMachine(never);
            setup.AllowUser((exe, args) => never());
            Check(setup.Inspect() == QzSetup.State.Ready, "repeat setup leaves trust intact");
            File.WriteAllText(allowed, entry.Replace("true", "false"));
            Refuses(() => setup.AllowUser((exe, args) => never()), QzSetup.Conflict);
            File.WriteAllText(allowed, entry);
            File.Move(allowed, Path.Combine(shared, "allowed.dat"));
            Check(setup.Inspect() == QzSetup.State.Ready, "shared allow list");
            File.WriteAllText(globalBlock, entry.ToUpperInvariant());
            Refuses(() => setup.AllowUser((exe, args) => never()), QzSetup.Blocked);
            File.Delete(globalBlock);
            File.WriteAllText(setup.Override, "another site");
            Refuses(() => setup.PrepareMachine(never), QzSetup.Conflict);
            Check(File.ReadAllText(setup.Override) == "another site", "other certificate preserved");
            File.Delete(setup.Override);
            File.WriteAllText(props, "  authcert.override = other.crt");
            Refuses(() => setup.PrepareMachine(never), QzSetup.Conflict);
            File.WriteAllText(props, "#authcert.override = example.crt");
            setup.PrepareMachine(never);
            Check(File.ReadAllText(setup.Override) == pem, "existing QZ installation reused");
            File.Delete(setup.ConsoleExe);
            Refuses(() => setup.PrepareMachine(never), QzSetup.Incomplete);
            Console.WriteLine("{0} checks passed", checks);
        }
        finally { Directory.Delete(root, true); }
    }
}
