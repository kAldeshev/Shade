<#
  Release signing for Shade updates.

    signing.ps1 -New                  create the key pair (once); writes src\UpdateKey.cs
    signing.ps1 -Sign <installer>     write <installer>.sig next to Shade-Setup-<x.y.z>.exe
    signing.ps1 -SignNewest <folder>  the same for the newest Shade-Setup-*.exe in a folder
    signing.ps1 -Export <file>        password-protected backup of the private key
    signing.ps1 -Import <file>        restore the private key from such a backup

  The private key lives in %USERPROFILE%\.shade-signing\private.key, encrypted with Windows
  DPAPI for this Windows account. It never goes into the repository. Shade installs an update
  only if its .sig verifies against a public key built into Shade (src\UpdateKey.cs).
  The signature covers the version and the SHA-256 of the installer:
      "Shade-Setup\n<x.y.z>\n<sha256 hex>"   RSA-3072, PSS, SHA-256
  If the private key is lost, installed copies can no longer update themselves:
  keep a backup made with -Export somewhere safe (a USB stick, a password manager).
#>
param([switch]$New, [string]$Sign, [string]$SignNewest, [string]$Export, [string]$Import)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
Add-Type -AssemblyName System.Core

$KeyDir  = Join-Path $env:USERPROFILE '.shade-signing'
$KeyFile = Join-Path $KeyDir 'private.key'
$Root    = Split-Path $PSScriptRoot -Parent
$PubFile = Join-Path $Root 'src\UpdateKey.cs'
$Entropy = [Text.Encoding]::UTF8.GetBytes('Shade release signing')
$Magic   = [Text.Encoding]::ASCII.GetBytes('SHADEKEY1')

function Save-Key([string]$xml) {
    New-Item -ItemType Directory -Force $KeyDir | Out-Null
    $b = [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($xml), $Entropy, 'CurrentUser')
    [IO.File]::WriteAllBytes($KeyFile, $b)
}

function Read-KeyXml {
    if (-not (Test-Path $KeyFile)) { throw "No signing key at $KeyFile. Run signing.ps1 -New (first time) or -Import <backup>." }
    $b = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile), $Entropy, 'CurrentUser')
    return [Text.Encoding]::UTF8.GetString($b)
}

function Get-PublicKeys {
    if (-not (Test-Path $PubFile)) { return @() }
    $src = [IO.File]::ReadAllText($PubFile)
    return @([regex]::Matches($src, '<RSAKeyValue>.*?</RSAKeyValue>') | ForEach-Object { $_.Value })
}

function Get-Message([string]$ver, [string]$hash) {
    return [Text.Encoding]::UTF8.GetBytes("Shade-Setup`n$ver`n$hash")
}

function Read-Password([string]$prompt) {
    $s = Read-Host $prompt -AsSecureString
    $p = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($s)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($p) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p) }
}

function Get-BackupKeys([string]$password, [byte[]]$salt) {
    # PBKDF2-HMAC-SHA256 through Windows CNG: the managed .NET Framework one takes minutes at this count
    if (-not ('ShadePbkdf2' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ShadePbkdf2
{
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr h, string alg, string impl, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptCloseAlgorithmProvider(IntPtr h, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDeriveKeyPBKDF2(IntPtr h, byte[] pw, int cbPw, byte[] salt, int cbSalt, ulong iterations, byte[] key, int cbKey, int flags);
    public static byte[] Derive(byte[] pw, byte[] salt, ulong iterations, int length)
    {
        IntPtr h;
        int st = BCryptOpenAlgorithmProvider(out h, "SHA256", null, 8);   // BCRYPT_ALG_HANDLE_HMAC_FLAG
        if (st != 0) throw new InvalidOperationException("BCryptOpenAlgorithmProvider: 0x" + st.ToString("x"));
        try
        {
            var key = new byte[length];
            st = BCryptDeriveKeyPBKDF2(h, pw, pw.Length, salt, salt.Length, iterations, key, length, 0);
            if (st != 0) throw new InvalidOperationException("BCryptDeriveKeyPBKDF2: 0x" + st.ToString("x"));
            return key;
        }
        finally { BCryptCloseAlgorithmProvider(h, 0); }
    }
}
'@
    }
    $k = [ShadePbkdf2]::Derive([Text.Encoding]::UTF8.GetBytes($password), $salt, 600000, 64)
    return @(, $k)
}

function Invoke-Sign([string]$path) {
    $file = (Resolve-Path $path).Path
    $name = Split-Path $file -Leaf
    if ($name -notmatch '^Shade-Setup-(\d+\.\d+\.\d+)\.exe$') { throw "Expected Shade-Setup-<x.y.z>.exe, got $name" }
    $ver  = $Matches[1]
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    $msg  = Get-Message $ver $hash

    $rsa = New-Object Security.Cryptography.RSACng
    $rsa.FromXmlString((Read-KeyXml))
    $sig = $rsa.SignData($msg, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)
    $rsa.Dispose()

    # the signature must verify with a key Shade actually carries
    $ok = $false
    foreach ($pub in Get-PublicKeys) {
        $v = New-Object Security.Cryptography.RSACng
        $v.FromXmlString($pub)
        if ($v.VerifyData($msg, $sig, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)) { $ok = $true }
        $v.Dispose()
    }
    if (-not $ok) { throw "The signing key does not match any public key in src\UpdateKey.cs - Shade would reject this update." }

    [IO.File]::WriteAllText("$file.sig", [Convert]::ToBase64String($sig))
    Write-Host "Signed: $name.sig (version $ver, sha256 $hash)"
}

function Export-Key([string]$path) {
    # check the target before asking for the password: relative paths count from the current folder
    $hint = "Pick an existing folder, for example `$HOME\Documents\shade-key.shadekey."
    try { $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path) } catch { throw "No such drive or folder: $path. $hint" }
    $dir = Split-Path $path -Parent
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) { throw "Folder not found: $dir. $hint" }
    if (Test-Path -LiteralPath $path) { throw "$path already exists; choose another name." }
    $xml = Read-KeyXml
    $p1 = Read-Password 'Password for the backup'
    $p2 = Read-Password 'Repeat the password'
    if ($p1 -ne $p2) { throw 'The passwords differ.' }
    if ($p1.Length -lt 10) { throw 'Use at least 10 characters.' }
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $salt = New-Object byte[] 16; $rng.GetBytes($salt)
    $k = Get-BackupKeys $p1 $salt
    $aes = [Security.Cryptography.Aes]::Create()
    $aes.Key = [byte[]]$k[0..31]; $aes.GenerateIV()
    $plain = [Text.Encoding]::UTF8.GetBytes($xml)
    $ct = $aes.CreateEncryptor().TransformFinalBlock($plain, 0, $plain.Length)
    $body = [byte[]]($Magic + $salt + $aes.IV + $ct)
    $hmac = New-Object Security.Cryptography.HMACSHA256(, [byte[]]$k[32..63])
    $tag = $hmac.ComputeHash([byte[]]$body)
    [IO.File]::WriteAllBytes($path, [byte[]]($body + $tag))
    Write-Host "Backup written: $path (restore with -Import; the password is needed)"
}

function Import-Key([string]$path) {
    if (Test-Path $KeyFile) { throw "A signing key already exists at $KeyFile." }
    $all = [IO.File]::ReadAllBytes((Resolve-Path $path).Path)
    if ($all.Length -lt 9 + 16 + 16 + 32 + 16 -or [Text.Encoding]::ASCII.GetString($all, 0, 9) -ne 'SHADEKEY1') { throw 'Not a Shade key backup.' }
    $body = $all[0..($all.Length - 33)]
    $tag = $all[($all.Length - 32)..($all.Length - 1)]
    $salt = $all[9..24]; $iv = $all[25..40]; $ct = $all[41..($all.Length - 33)]
    $k = Get-BackupKeys (Read-Password 'Backup password') ([byte[]]$salt)
    $hmac = New-Object Security.Cryptography.HMACSHA256(, [byte[]]$k[32..63])
    $check = $hmac.ComputeHash([byte[]]$body)
    if ([Convert]::ToBase64String($check) -ne [Convert]::ToBase64String([byte[]]$tag)) { throw 'Wrong password or a damaged backup.' }
    $aes = [Security.Cryptography.Aes]::Create()
    $aes.Key = [byte[]]$k[0..31]; $aes.IV = [byte[]]$iv
    $plain = $aes.CreateDecryptor().TransformFinalBlock([byte[]]$ct, 0, $ct.Length)
    Save-Key ([Text.Encoding]::UTF8.GetString($plain))
    Write-Host "Signing key restored to $KeyFile"
}

if ($New) {
    if (Test-Path $KeyFile) { throw "A signing key already exists at $KeyFile. Installed copies of Shade trust it; a new one would break their updates." }
    $gen = New-Object Security.Cryptography.RSACryptoServiceProvider(3072)
    $gen.PersistKeyInCsp = $false
    Save-Key $gen.ToXmlString($true)
    $pub = $gen.ToXmlString($false)
    $gen.Dispose()
    $cs = @"
namespace Shade
{
    /// <summary>
    /// Public keys an update installer must be signed with (installer\signing.ps1 -New writes this file).
    /// The private key stays on the release machine. To rotate keys, add the new one here first and
    /// release with the old one, so installed copies learn the new key before it is needed.
    /// </summary>
    static class UpdateKey
    {
        public static readonly string[] Keys =
        {
            "$pub",
        };
    }
}
"@
    [IO.File]::WriteAllText($PubFile, $cs)
    Write-Host "Key pair created. Private key: $KeyFile (DPAPI, this Windows account). Public key: src\UpdateKey.cs"
    Write-Host "Make a backup now:  powershell -ExecutionPolicy Bypass -File installer\signing.ps1 -Export <file>"
}
elseif ($Sign) { Invoke-Sign $Sign }
elseif ($SignNewest) {
    $f = Get-ChildItem -Path $SignNewest -Filter 'Shade-Setup-*.exe' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $f) { throw "No Shade-Setup-*.exe in $SignNewest" }
    Invoke-Sign $f.FullName
}
elseif ($Export) { Export-Key $Export }
elseif ($Import) { Import-Key $Import }
else {
    Write-Host 'Usage: signing.ps1 -New | -Sign <installer> | -SignNewest <folder> | -Export <file> | -Import <file>'
}
