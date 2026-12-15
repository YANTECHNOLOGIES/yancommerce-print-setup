# Run only on a fresh, disposable GitHub-hosted Windows runner.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'This test installs software and requires a disposable Windows runner.'
}
$dir = Join-Path $env:ProgramFiles 'QZ Tray'
$exe = Join-Path $env:TEMP 'YanCommercePrintSetup\YanCommercePrintSetup.exe'
$binary = [Reflection.Assembly]::LoadFrom($exe)
$type = $binary.GetType('PrintSetup', $true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
if (!$type.GetMethod('Administrator', $flags).Invoke($null, $null)) { throw 'Expected an elevated runner.' }
function Read-Setup {
    $type.GetMethod('OnThisComputer', $flags).Invoke($null, $null)
}
function Confirm-State([string]$Expected) {
    $setup = Read-Setup
    $state = $setup.GetType().GetMethod('Inspect', [Reflection.BindingFlags]'Instance,NonPublic').Invoke($setup, $null)
    Write-Host "Assistant state $state"
    if ($state.ToString() -ne $Expected) { throw "Expected $Expected" }
}
function Invoke-Preparation {
    $child = Start-Process -FilePath $exe -ArgumentList '--prepare' -PassThru
    if (!$child.WaitForExit(90000)) {
        Write-Host "Window $($child.MainWindowTitle)"
        if (Test-Path $dir) { Get-ChildItem $dir -Name }
        throw 'Machine setup timed out'
    }
    if ($child.ExitCode -ne 0) { throw "Preparation failed $($child.ExitCode)" }
}
function Grant-PrinterAccess {
    $setup = Read-Setup
    $run = [Delegate]::CreateDelegate([Action[string,string]], $type.GetMethod('Run', $flags))
    $setup.GetType().GetMethod('AllowUser', [Reflection.BindingFlags]'Instance,NonPublic').Invoke($setup, @($run))
}
Write-Host "Windows $([Environment]::OSVersion.Version) $env:PROCESSOR_ARCHITECTURE"
$signature = Get-AuthenticodeSignature $exe
Write-Host "Assistant Authenticode status $($signature.Status)"
if ($signature.Status -ne 'NotSigned') { throw 'Expected an unsigned test build' }
Confirm-State Missing
Invoke-Preparation
$override = Join-Path $dir 'override.crt'
$hash = (Get-FileHash $override).Hash
if ($hash -ne (Get-FileHash (Join-Path $PSScriptRoot 'YanCommerce.crt')).Hash) { throw 'Certificate mismatch' }
Get-ChildItem $dir -Filter 'qz-tray*.exe' | ForEach-Object {
    Write-Host $_.Name $_.VersionInfo.ProductVersion (Get-AuthenticodeSignature $_.FullName).Status
}
Grant-PrinterAccess
Confirm-State Ready
Invoke-Preparation
Grant-PrinterAccess
Confirm-State Ready
if ($hash -ne (Get-FileHash $override).Hash) { throw 'Certificate changed on second install' }
Write-Host 'Fresh install and repeat setup verified'
$java = Join-Path $dir 'runtime\bin\java.exe'
if (!(Test-Path $java)) { $java = (Get-ChildItem -Path $dir -Recurse -Filter 'java.exe' | Select-Object -First 1).FullName }
if (!$java) { throw 'Missing QZ Java runtime' }
$check = Join-Path $env:RUNNER_TEMP 'CheckTrust.java'
@'
import java.nio.file.*;
public class CheckTrust {
    public static void main(String[] args) throws Exception {
        Class<?> type = Class.forName("qz.auth.Certificate");
        Object cert = type.getConstructor(String.class).newInstance(Files.readString(Paths.get(args[0])));
        for (String method : new String[]{"isTrusted", "isSaved", "isBlocked"}) {
            boolean value = (boolean) type.getMethod(method).invoke(cert);
            System.out.println(method + " = " + value);
            if (value == method.equals("isBlocked")) throw new AssertionError(method);
        }
        System.exit(0);
    }
}
'@ | Set-Content -Encoding ASCII $check
& javac --release 17 $check
if ($LASTEXITCODE) { throw 'Cannot compile QZ trust check' }
& $java '-Djava.awt.headless=true' -cp "$env:RUNNER_TEMP;$dir\qz-tray.jar" CheckTrust $override
if ($LASTEXITCODE) { throw 'Trust verification failed' }

# Use a one-day test identity for the two real signed jobs. Only this process
# trusts the extra root. The installed YanCommerce public certificate is unchanged.
$work = $env:RUNNER_TEMP
$ProgressPreference = 'SilentlyContinue'
$archive = Join-Path $work 'qz-tray.tgz'
Invoke-WebRequest -UseBasicParsing -Uri 'https://registry.npmjs.org/qz-tray/-/qz-tray-2.2.6.tgz' -OutFile $archive
$sha = [Security.Cryptography.SHA512]::Create()
try { $digest = [Convert]::ToBase64String($sha.ComputeHash([IO.File]::ReadAllBytes($archive))) } finally { $sha.Dispose() }
if ($digest -cne 'b9w0vcjHSdKiOq1jL/KXfb3IvgaIc/BeQv9JuJ3nTEoqSUZfIGKLAyKTS+akHSXrR64R0UwEDmw20GvD2di/Pg==') {
    throw 'QZ Tray JavaScript 2.2.6 failed its integrity check'
}
& tar -xzf $archive -C $work package/qz-tray.js
if ($LASTEXITCODE) { throw 'Cannot extract QZ client' }
$testCert = Join-Path $work 'test.crt'
$testKey = Join-Path $work 'test.key'
& openssl req -x509 -newkey rsa:2048 -sha256 -days 1 -nodes -keyout $testKey -out $testCert -subj '/CN=Receipt test/O=Test/C=MA'
if ($LASTEXITCODE) { throw 'Cannot generate ephemeral test identity' }
$process = $null
try {
    Start-Service Spooler
    $port = Join-Path $env:windir 'Temp\receipt-check.prn'
    $driver = 'Generic / Text Only'
    Add-PrinterDriver -Name $driver
    Add-PrinterPort -Name $port
    Add-Printer -Name 'Receipt test' -DriverName $driver -PortName $port
    Write-Host 'Windows test queue created'
    # The fresh installer may have launched the GUI version. Only stop our disposable copy.
    $trayCheck = $type.GetMethod('TrayOpen', $flags)
    Write-Host "Assistant detects QZ running: $($trayCheck.Invoke($null, @((Read-Setup))))"
    Get-CimInstance Win32_Process | Where-Object {
        $_.ExecutablePath -like "$dir\*" -and $_.Name -in @('qz-tray.exe','qz-tray-console.exe','java.exe','javaw.exe')
    } | ForEach-Object {
        Write-Host "Closing disposable QZ instance $($_.ExecutablePath)"
        Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue
    }
    Start-Sleep -Seconds 2
    $argsQz = @("-Dauthcert.override=$testCert", '-jar', 'qz-tray.jar', '--headless')
    $process = Start-Process -FilePath $java -WorkingDirectory $dir -ArgumentList $argsQz -PassThru -RedirectStandardOutput "$work\qz.log" -RedirectStandardError "$work\qz.err"
    Start-Sleep -Seconds 4
    if ($process.HasExited) { throw 'QZ server exited' }
    & node (Join-Path $PSScriptRoot 'windows-spool.cjs') $port
    if ($LASTEXITCODE) { throw 'Print verification failed' }
} finally {
    if ($process -and !$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    Remove-Item -LiteralPath $testKey -ErrorAction SilentlyContinue
    foreach ($log in @("$work\qz.log", "$work\qz.err")) {
        if (Test-Path $log) { Get-Content $log -Tail 18 }
    }
}
