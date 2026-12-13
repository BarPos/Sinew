<#
.SYNOPSIS
Installs Sinew on Windows, or updates an existing install to the latest release.

.DESCRIPTION
    irm https://github.com/BarPos/Sinew/releases/latest/download/install.ps1 | iex

Asks whether to install for you alone (%LOCALAPPDATA%\Programs\Sinew) or for everyone on this
computer (%ProgramFiles%\Sinew, as administrator), and adds that folder to PATH. When Sinew is already
installed, running the script again updates that copy.

.PARAMETER Scope
User installs for you alone, Machine for everyone. Also read from SINEW_INSTALL_SCOPE.

.PARAMETER Version
A version to install instead of the latest, e.g. 2026.12.20.5.a1b2c3d. Also read from SINEW_VERSION.
#>
param(
    [string] $Scope = $env:SINEW_INSTALL_SCOPE,
    [string] $Version = $env:SINEW_VERSION
)

# Everything runs inside a function, so that with 'irm | iex' the settings below stay out of your
# session, and a failure does not close your PowerShell window.
class InstallError : Exception {
    InstallError([string] $Message) : base($Message) {}
}

function Install-Sinew([string] $Scope, [string] $Version) {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    Set-StrictMode -Version 3.0

    $Repo = 'BarPos/Sinew'
    $Api = if ($env:SINEW_RELEASES_API) { $env:SINEW_RELEASES_API.TrimEnd('/') } else { "https://api.github.com/repos/$Repo/releases" }
    $Downloads = if ($env:SINEW_RELEASES_DOWNLOAD) { $env:SINEW_RELEASES_DOWNLOAD.TrimEnd('/') } else { "https://github.com/$Repo/releases/download" }
    $ScriptUrl = "https://github.com/$Repo/releases/latest/download/install.ps1"
    $UserDir = Join-Path $env:LOCALAPPDATA 'Programs\Sinew'
    $MachineDir = Join-Path $env:ProgramFiles 'Sinew'

    function Stop-Install([string] $Message) {
        throw [InstallError]::new($Message)
    }

    # Windows PowerShell 5.1 may not offer TLS 1.2 to GitHub by default.
    if ($PSVersionTable.PSVersion.Major -lt 6) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    }

    $Headers = @{ 'User-Agent' = 'sinew-install' }

    # --- Platform -----------------------------------------------------------------------------------

    # The processor of the computer, not of this PowerShell: an x64 PowerShell running under emulation
    # on Windows on Arm reports AMD64 in its environment, but the registry has the real one.
    $Arch = $null
    try {
        $Arch = (Get-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment' -Name PROCESSOR_ARCHITECTURE -ErrorAction Stop).PROCESSOR_ARCHITECTURE
    }
    catch {
        $Arch = $null
    }
    if (-not $Arch) {
        $Arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
    }
    $Rid = switch ($Arch) {
        'AMD64' { 'win-x64' }
        'ARM64' { 'win-arm64' }
        default { Stop-Install "Sinew has no build for $Arch processors" }
    }

    # --- Where to install ---------------------------------------------------------------------------

    if ($Scope) {
        switch ($Scope.ToLowerInvariant()) {
            'user' { $Scope = 'User' }
            'machine' { $Scope = 'Machine' }
            'system' { $Scope = 'Machine' }
            default { Stop-Install "Scope must be User or Machine, not '$Scope'" }
        }
    }

    $UserExe = Join-Path $UserDir 'sinew.exe'
    $MachineExe = Join-Path $MachineDir 'sinew.exe'

    if (-not $Scope) {
        # Rerunning the script updates the copy you already have; the one first on PATH wins.
        $first = Get-Command sinew.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($first -and $first.Source -eq $UserExe) { $Scope = 'User' }
        elseif ($first -and $first.Source -eq $MachineExe) { $Scope = 'Machine' }
        elseif (Test-Path $UserExe) { $Scope = 'User' }
        elseif (Test-Path $MachineExe) { $Scope = 'Machine' }
    }

    if (-not $Scope) {
        $interactive = [Environment]::UserInteractive -and -not [Console]::IsInputRedirected
        if ($interactive) {
            Write-Host 'Install Sinew for:'
            Write-Host "  1) just you                    ($UserDir)"
            Write-Host "  2) everyone on this computer   ($MachineDir, needs administrator)"
            while (-not $Scope) {
                $choice = Read-Host 'Choose 1 or 2 [1]'
                switch ($choice) {
                    '' { $Scope = 'User' }
                    '1' { $Scope = 'User' }
                    '2' { $Scope = 'Machine' }
                    default { Write-Host 'Please type 1 or 2.' }
                }
            }
        }
        else {
            $Scope = 'User'
            Write-Host 'No console to ask on, so installing for you alone. Use -Scope Machine to install for everyone.'
        }
    }

    $Dir = if ($Scope -eq 'User') { $UserDir } else { $MachineDir }
    $Exe = Join-Path $Dir 'sinew.exe'

    # --- Installing for everyone needs administrator: run this script again, elevated ---------------

    if ($Scope -eq 'Machine') {
        $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
        if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            $script = $PSCommandPath
            if (-not $script) {
                # Started with 'irm ... | iex', so there is no file to hand over: fetch one.
                $script = Join-Path ([IO.Path]::GetTempPath()) "sinew-install-$PID.ps1"
                Invoke-WebRequest -UseBasicParsing -Headers $Headers -Uri $ScriptUrl -OutFile $script
            }
            $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$script`"", '-Scope', 'Machine')
            if ($Version) { $arguments += @('-Version', $Version) }
            Write-Host 'Installing for everyone needs administrator rights; Windows will ask for them.'
            $shell = (Get-Process -Id $PID).Path
            try {
                $process = Start-Process -FilePath $shell -ArgumentList $arguments -Verb RunAs -Wait -PassThru
            }
            catch {
                Stop-Install 'administrator rights were not given, so nothing was installed'
            }
            if ($process.ExitCode -ne 0) {
                Stop-Install "the installer running as administrator failed (exit code $($process.ExitCode))"
            }
            if (Test-Path $Exe) {
                $installed = & $Exe --version
                Write-Host "Sinew $installed is installed for everyone in $Dir. Open a new terminal to use it."
            }
            return
        }
    }

    $Current = $null
    if (Test-Path $Exe) {
        $env:SINEW_NO_UPDATE_CHECK = '1'
        try { $Current = (& $Exe --version 2>$null | Out-String).Trim() } catch { $Current = $null }
        Remove-Item Env:SINEW_NO_UPDATE_CHECK -ErrorAction SilentlyContinue
    }

    # --- Which release ------------------------------------------------------------------------------

    if ($Version) {
        $Version = $Version.TrimStart('v')
    }
    else {
        try {
            $release = Invoke-RestMethod -UseBasicParsing -Headers $Headers -Uri "$Api/latest"
        }
        catch {
            Stop-Install "could not read the latest release from GitHub; is there a published release yet? ($($_.Exception.Message))"
        }
        $Version = ([string] $release.tag_name).TrimStart('v')
    }
    $Tag = "v$Version"

    if ($Current -eq $Version) {
        Write-Host "Sinew $Version is already installed in $Dir and up to date."
        return
    }

    # --- Download, check and install ----------------------------------------------------------------

    $Work = Join-Path ([IO.Path]::GetTempPath()) "sinew-install-$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $Work | Out-Null
    try {
        try {
            $sums = (Invoke-WebRequest -UseBasicParsing -Headers $Headers -Uri "$Downloads/$Tag/SHA256SUMS").Content
        }
        catch {
            Stop-Install "could not download SHA256SUMS for $Version; check that version $Version exists ($($_.Exception.Message))"
        }
        if ($sums -is [byte[]]) { $sums = [Text.Encoding]::UTF8.GetString($sums) }

        $hashes = @{}
        foreach ($line in ($sums -split "`n")) {
            $parts = $line.Trim() -split '\s+', 2
            if ($parts.Count -eq 2) { $hashes[$parts[1].TrimStart('*')] = $parts[0] }
        }

        $Asset = "sinew-$Version-$Rid.zip"
        if (-not $hashes.ContainsKey($Asset) -and $Rid -eq 'win-arm64') {
            # Releases made before the Arm64 build existed have only the x64 build, which Windows on Arm runs under emulation.
            $Rid = 'win-x64'
            $Asset = "sinew-$Version-$Rid.zip"
        }
        if (-not $hashes.ContainsKey($Asset)) { Stop-Install "Sinew $Version has no build for $Rid" }
        $expected = $hashes[$Asset]

        Write-Host "Downloading Sinew $Version for $Rid..."
        $zip = Join-Path $Work $Asset
        try {
            Invoke-WebRequest -UseBasicParsing -Headers $Headers -Uri "$Downloads/$Tag/$Asset" -OutFile $zip
        }
        catch {
            Stop-Install "could not download $Asset ($($_.Exception.Message))"
        }

        $actual = (Get-FileHash -Algorithm SHA256 -Path $zip).Hash
        if ($actual -ne $expected) {
            Stop-Install "the download of $Asset is damaged (SHA-256 $actual, expected $expected); nothing was changed"
        }

        $unpacked = Join-Path $Work 'unpacked'
        Expand-Archive -Path $zip -DestinationPath $unpacked
        $newExe = Join-Path $unpacked 'sinew.exe'
        if (-not (Test-Path $newExe)) { Stop-Install "$Asset has no sinew.exe inside" }

        New-Item -ItemType Directory -Force -Path $Dir | Out-Null
        # A running sinew.exe cannot be overwritten but can be renamed, so move it aside first.
        $old = "$Exe.old"
        if (Test-Path $old) { Remove-Item $old -Force -ErrorAction SilentlyContinue }
        if (Test-Path $Exe) { Move-Item -Force $Exe $old }
        try {
            Copy-Item -Path $newExe -Destination $Exe
        }
        catch {
            if (Test-Path $old) { Move-Item -Force $old $Exe }
            throw
        }
        Remove-Item $old -Force -ErrorAction SilentlyContinue
    }
    finally {
        Remove-Item -Recurse -Force $Work -ErrorAction SilentlyContinue
    }

    if ($Current) {
        Write-Host "Updated Sinew $Current to $Version in $Dir."
    }
    elseif ($Scope -eq 'User') {
        Write-Host "Installed Sinew $Version for you in $Dir."
    }
    else {
        Write-Host "Installed Sinew $Version for everyone in $Dir."
    }

    # --- PATH ---------------------------------------------------------------------------------------

    $target = if ($Scope -eq 'User') { [EnvironmentVariableTarget]::User } else { [EnvironmentVariableTarget]::Machine }
    $path = [Environment]::GetEnvironmentVariable('Path', $target)
    $entries = @(if ($path) { $path -split ';' | Where-Object { $_ } })
    if ($entries -notcontains $Dir) {
        [Environment]::SetEnvironmentVariable('Path', (($entries + $Dir) -join ';'), $target)
        Write-Host "Added $Dir to your PATH. Open a new terminal to use sinew."
    }
    if (($env:Path -split ';') -notcontains $Dir) {
        $env:Path = "$env:Path;$Dir"
    }

    Write-Host "Run 'sinew --help' to get started, and 'sinew update' (or this script again) to update."
}

try {
    Install-Sinew -Scope $Scope -Version $Version
}
catch [InstallError] {
    Write-Host "sinew install: $($_.Exception.Message)" -ForegroundColor Red
    if ($PSCommandPath) { exit 1 }
}
