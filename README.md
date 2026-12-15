# YanCommerce Print Setup

[![Windows tests](https://github.com/YANTECHNOLOGIES/yancommerce-print-setup/actions/workflows/windows.yml/badge.svg)](https://github.com/YANTECHNOLOGIES/yancommerce-print-setup/actions/workflows/windows.yml)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A Windows assistant for setting up receipt printing with YanCommerce and [QZ Tray](https://qz.io/). It installs QZ Tray if needed and configures QZ to trust requests signed by YanCommerce. The cashier chooses the printer and paper width in YanCommerce.

> **Unsigned test prerelease.** Use a disposable Windows machine. Keep this build off production tills. Leave Windows security protections enabled.
>
> **Version de test non signée.** Utilisez un ordinateur de test. Ne l’installez pas sur une caisse en production.

[Releases](https://github.com/YANTECHNOLOGIES/yancommerce-print-setup/releases) · [Code signing policy](#code-signing-policy) · [Removal](#remove-the-configuration) · [Security](SECURITY.md)

## Before you start

- Use 64-bit Windows with .NET Framework 4.8 and internet access. Windows CI covers x64. The ARM64 download is pinned but still needs a native Windows ARM64 test.
- Start the assistant as the intended Windows user. An administrator may need to approve installation and machine-wide changes.
- Install the printer driver separately. The assistant does not replace drivers or submit print jobs.
- Only proceed if you intend to trust YanCommerce on this PC. QZ evaluates the signing identity for its supported operations. Trust can extend beyond one printer, browser profile or website.

## Essai sous Windows

1. Sur un PC de test, vérifiez le fichier téléchargé et lancez **YanCommercePrintSetup.exe** depuis le compte Windows qui utilisera l’imprimante.
2. Cliquez sur **Configurer**. Windows peut demander l’accord d’un administrateur. Si l’assistant signale un autre certificat ou un blocage, arrêtez-vous et consultez votre administrateur.
3. Si l’assistant demande de relancer QZ Tray, terminez les impressions en cours. Quittez QZ Tray depuis son icône près de l’heure et cliquez sur **Continuer**.
4. Dans YanCommerce, cliquez sur **Rechercher les imprimantes** et choisissez la file Windows de votre imprimante, par exemple **POS-80**. Vérifiez la largeur du papier.
5. Cliquez sur **Tester l’impression** une seule fois. Vérifiez le ticket avant d’enregistrer. Si rien ne sort, vérifiez la file d’attente avant de réessayer.

An offline session or an unsigned request can still trigger a QZ permission prompt. A saved printer selection and QZ certificate trust are separate settings.

## What changes on the PC

[QzSetup.cs](QzSetup.cs) selects the official [QZ Tray 2.3.0+1 installer](https://github.com/qzind/tray/releases/tag/v2.3.0) for the processor and verifies its SHA-256 digest before running it. An existing standard installation is reused. The assistant declines an unrecognized installation, a conflicting override or an explicit block for this certificate.

The assistant adds the [public certificate](YanCommerce.crt) as `%ProgramFiles%\QZ Tray\override.crt`. That file affects QZ Tray for the whole machine. The assistant does not import it into the Windows root store. It runs QZ’s `--allow` under the current user and checks the user and shared QZ lists. The private key used by the signing service stays outside this project.

The certificate’s SHA-256 fingerprint, computed over DER, is `E5748515CDFAC1230C67B594F5CFF135DC151AEED6E0AA8F130A3D8C5D6BD7F7`. This is distinct from the download checksum and from Windows Authenticode.

## Remove the configuration

1. Finish any print jobs and exit QZ Tray. Ask an administrator to check the fingerprint of `override.crt` with the command below. If it differs, leave the file in place.
2. If the fingerprint matches and no other user needs this configuration, remove only that file. Restart QZ Tray and remove the YanCommerce entry from **Advanced → Site Manager → Allowed**. An administrator may need to remove a shared entry. Preserve all unrelated entries.
3. Delete the standalone assistant. If no other application needs QZ Tray, it can also be uninstalled through **Settings → Apps → Installed apps**.

```powershell
$path = Join-Path $env:ProgramFiles 'QZ Tray\override.crt'
$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($path)
$sha = [System.Security.Cryptography.SHA256]::Create()
try { [BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '') }
finally { $sha.Dispose(); $cert.Dispose() }
```

## Build and test

Use Windows PowerShell 5.1 from the repository root with .NET Framework 4.8 installed.

```powershell
.\build.ps1
```

The build runs filesystem tests and outputs `%TEMP%\YanCommercePrintSetup\YanCommercePrintSetup.exe`. Building alone makes no printer or QZ changes.

[Windows CI](.github/workflows/windows.yml) installs QZ on a disposable runner, repeats setup and checks the public certificate in a fresh QZ process. It then uses an ephemeral test key for two signed ESC/POS jobs over separate connections. A file-backed Windows print queue lets the test compare every byte. The runner is elevated, so the interactive administrator prompt, a cashier account and physical paper output still need hands-on validation.

## Code signing policy

Current prereleases are **unsigned**. No third-party signing service has approved this project. A QZ message signature authenticates a request to QZ Tray. An Authenticode signature identifies the publisher of a Windows executable.

- **Authors and reviewers** are project maintainers with write access. Maintainers review external contributions, including changes to the build and workflow.
- **Release approvers** are [YanTechnologies organization owners](https://github.com/orgs/YANTECHNOLOGIES/people?query=role%3Aowner). A maintainer checks the source commit, Windows test results and artifact digest before publishing a release. Signing requires manual approval.
- The release page provides `SHA256SUMS`. Compare it with `Get-FileHash .\YanCommercePrintSetup.exe -Algorithm SHA256`. A matching checksum checks file integrity. It does not establish a trusted publisher.

## Privacy and licensing

The assistant has no analytics. It requests the QZ installer from GitHub when installation is needed. GitHub receives ordinary download request data. QZ Tray can contact QZ Industries for certificate revocation checks. See the [GitHub privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) and [QZ privacy policy](https://qz.io/privacy/). The assistant does not read receipts, customer records or YanCommerce login credentials.

YanCommerce Print Setup is distributed under the [MIT license](LICENSE). QZ Tray is a separate download maintained by [QZ Industries](https://github.com/qzind/tray) under its own license.
