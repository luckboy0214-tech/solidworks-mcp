param(
    [Parameter(Mandatory = $true)]
    [string]$RequestPath
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

function Resolve-SolidWorksDir {
    if ($env:SOLIDWORKS_DIR -and (Test-Path -LiteralPath $env:SOLIDWORKS_DIR)) {
        return $env:SOLIDWORKS_DIR
    }
    $candidates = @(
        'C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS',
        'D:\SOLIDWORKS Corp\SOLIDWORKS',
        'E:\SOLIDWORKS Corp\SOLIDWORKS'
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath (Join-Path $c 'SLDWORKS.exe')) {
            return $c
        }
    }
    return $candidates[0]
}

$swBaseDir = Resolve-SolidWorksDir
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csFile = Join-Path $scriptDir 'SwBridge.cs'

function Write-JsonResult {
    param([hashtable]$Payload)
    $json = $Payload | ConvertTo-Json -Depth 8 -Compress
    [Console]::Out.WriteLine($json)
}

function Get-RunningSwProcess {
    $p = Get-Process -Name 'SLDWORKS' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($p) {
        return @{
            running     = $true
            pid         = $p.Id
            windowTitle = $p.MainWindowTitle
            memoryMB    = [math]::Round($p.WorkingSet64 / 1MB, 1)
        }
    }
    return @{
        running     = $false
        pid         = $null
        windowTitle = ''
        memoryMB    = 0
    }
}

function Find-SwInteropDlls {
    $swDll = @(
        (Join-Path $swBaseDir 'SolidWorks.Interop.sldworks.dll'),
        (Join-Path $swBaseDir 'api\redist\SolidWorks.Interop.sldworks.dll')
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

    $constDll = @(
        (Join-Path $swBaseDir 'SolidWorks.Interop.swconst.dll'),
        (Join-Path $swBaseDir 'api\redist\SolidWorks.Interop.swconst.dll')
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

    return @{ SwDll = $swDll; ConstDll = $constDll }
}

function Load-SwBridge {
    if ('SwMcpBridge.Bridge' -as [type]) { return }

    $dlls = Find-SwInteropDlls
    if (-not $dlls.SwDll) {
        throw "SolidWorks.Interop.sldworks.dll not found under $swBaseDir. Set SOLIDWORKS_DIR environment variable to your SOLIDWORKS installation folder."
    }

    # Cache compiled bridge assembly in TEMP for instant (<50ms) subsequent calls
    $cacheDir = Join-Path $env:TEMP 'solidworks-mcp-bridge'
    if (-not (Test-Path -LiteralPath $cacheDir)) {
        $null = New-Item -ItemType Directory -Path $cacheDir -Force
    }
    $cachedDll = Join-Path $cacheDir 'SwMcpBridge_v1.dll'
    $csTime = (Get-Item -LiteralPath $csFile).LastWriteTimeUtc

    $needCompile = $true
    if (Test-Path -LiteralPath $cachedDll) {
        if ((Get-Item -LiteralPath $cachedDll).LastWriteTimeUtc -ge $csTime) {
            $needCompile = $false
        }
    }

    $null = [System.Reflection.Assembly]::LoadFrom($dlls.SwDll)
    if ($dlls.ConstDll) {
        $null = [System.Reflection.Assembly]::LoadFrom($dlls.ConstDll)
    }

    if ($needCompile) {
        $refs = @($dlls.SwDll, 'System.Web.Extensions')
        if ($dlls.ConstDll) { $refs += $dlls.ConstDll }
        $src = Get-Content -LiteralPath $csFile -Raw -Encoding UTF8
        try {
            Add-Type -TypeDefinition $src -ReferencedAssemblies $refs -OutputAssembly $cachedDll -OutputType Library -ErrorAction Stop
        } catch {
            Add-Type -TypeDefinition $src -ReferencedAssemblies $refs -ErrorAction Stop
            return
        }
    }

    $null = [System.Reflection.Assembly]::LoadFrom($cachedDll)
}

try {
    if (-not (Test-Path -LiteralPath $RequestPath)) {
        throw "Request file not found: $RequestPath"
    }
    $rawReq = Get-Content -LiteralPath $RequestPath -Raw -Encoding UTF8
    $req = $rawReq | ConvertFrom-Json
    $action = ([string]$req.action).ToUpperInvariant()

    Load-SwBridge

    # Native C# (.cs) SOLIDWORKS API script runner via run_macro
    if ($action -eq 'RUN_MACRO' -and ([System.IO.Path]::GetExtension([string]$req.macroPath).ToLowerInvariant() -eq '.cs')) {
        $macroCs = [string]$req.macroPath
        if (-not (Test-Path -LiteralPath $macroCs)) {
            throw "C# macro file not found: $macroCs"
        }
        $dlls = Find-SwInteropDlls
        $refs = @($dlls.SwDll, 'System.Web.Extensions')
        if ($dlls.ConstDll) { $refs += $dlls.ConstDll }
        $macroSrc = Get-Content -LiteralPath $macroCs -Raw -Encoding UTF8
        $types = Add-Type -TypeDefinition $macroSrc -ReferencedAssemblies $refs -PassThru -ErrorAction Stop
        $targetType = $types | Where-Object { $_.FullName -eq [string]$req.moduleName -or $_.Name -eq [string]$req.moduleName } | Select-Object -First 1
        if (-not $targetType) {
            throw "Type '$($req.moduleName)' not found in $macroCs"
        }
        $method = $targetType.GetMethod([string]$req.procName)
        if (-not $method) {
            throw "Method '$($req.procName)' not found on type '$($targetType.FullName)'"
        }
        $swApp = [SwMcpBridge.Bridge]::GetActiveApp($true)
        if ($null -eq $swApp) {
            throw 'SOLIDWORKS is not running or COM unavailable.'
        }
        $outVal = $method.Invoke($null, @($swApp))
        if ($outVal -is [string] -and $outVal.Trim().StartsWith('{')) {
            [Console]::Out.WriteLine($outVal)
        } else {
            Write-JsonResult @{ ok = $true; result = [string]$outVal }
        }
        exit 0
    }

    if ($action -eq 'LAUNCH') {
        $swExe = [string]$req.exePath
        $waitSec = if ($req.waitSeconds) { [int]$req.waitSeconds } else { 35 }
        $statusJson = [SwMcpBridge.Bridge]::Execute('{"action":"STATUS"}', $swBaseDir)
        $statusObj = $statusJson | ConvertFrom-Json
        $alreadyRunning = [bool]$statusObj.comConnected

        if (-not $alreadyRunning) {
            $proc = Get-RunningSwProcess
            if (-not $proc.running) {
                if ($swExe -and (Test-Path -LiteralPath $swExe)) {
                    $null = Start-Process -FilePath $swExe -PassThru
                }
            }
            $deadline = (Get-Date).AddSeconds($waitSec)
            while ((Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 800
                $st = ([SwMcpBridge.Bridge]::Execute('{"action":"STATUS"}', $swBaseDir)) | ConvertFrom-Json
                if ($st.comConnected -and -not [string]::IsNullOrWhiteSpace($st.revision)) {
                    $statusObj = $st
                    break
                }
            }
        }

        $procNow = Get-RunningSwProcess
        Write-JsonResult @{
            ok             = $true
            alreadyRunning = $alreadyRunning
            comConnected   = [bool]$statusObj.comConnected
            revision       = [string]$statusObj.revision
            process        = $procNow
        }
        exit 0
    }

    $resJson = [SwMcpBridge.Bridge]::Execute($rawReq, $swBaseDir)

    if ($action -eq 'STATUS') {
        $resObj = $resJson | ConvertFrom-Json
        $proc = Get-RunningSwProcess
        Write-JsonResult @{
            ok           = [bool]$resObj.ok
            interopMode  = [string]$resObj.interopMode
            process      = $proc
            comConnected = [bool]$resObj.comConnected
            revision     = [string]$resObj.revision
            docCount     = [int]$resObj.docCount
            activeDoc    = @{
                title = [string]$resObj.activeDoc.title
                path  = [string]$resObj.activeDoc.path
                type  = [string]$resObj.activeDoc.type
            }
            templates    = @{
                part     = [string]$resObj.templates.part
                assembly = [string]$resObj.templates.assembly
            }
        }
        exit 0
    }

    [Console]::Out.WriteLine($resJson)
    exit 0
} catch {
    $ln = $_.InvocationInfo.ScriptLineNumber
    $cd = ($_.InvocationInfo.Line).Trim()
    Write-JsonResult @{
        ok    = $false
        error = "$($_.Exception.Message) [at line ${ln}: ${cd}]"
    }
    exit 0
}
