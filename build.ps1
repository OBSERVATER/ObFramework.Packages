param([string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression

$unity = Join-Path $PSScriptRoot 'Unity/com.obframework.editor'
$godot = Join-Path $PSScriptRoot 'Godot/obframework-editor'
$core = Join-Path $PSScriptRoot 'Core/ObFramework.Editor.Core'
$status = Join-Path $PSScriptRoot 'Core/Status/ObfEditorStatus.cs'
$package = Get-Content -Raw -LiteralPath "$unity/package.json" | ConvertFrom-Json
$version = $package.version
if ($package.name -ne 'com.obframework.editor' -or $version -notmatch '^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$') {
    throw 'Invalid UPM name or version.'
}
if ((Get-Content -LiteralPath "$godot/addons/obf/plugin.cfg") -cnotcontains "version=`"$version`"") {
    throw 'Godot plugin.cfg and Unity package.json versions must match.'
}

function Add-EditorSource($Archive, $Path, $Text) {
    $entry = $Archive.CreateEntry($Path)
    $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
    $writer = [IO.StreamWriter]::new($entry.Open(), [Text.UTF8Encoding]::new($false))
    try { $writer.Write($Text) } finally { $writer.Dispose() }
}

function New-EditorArchive($Engine, $Sources) {
    $path = Join-Path $OutputDirectory "ObFramework.Editor.$Engine.$version.zip"
    $buffer = [IO.MemoryStream]::new()
    $archive = [IO.Compression.ZipArchive]::new($buffer, [IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        $info = [ordered]@{engine=$Engine; version=$version} | ConvertTo-Json -Compress
        Add-EditorSource $archive 'editor.json' $info
        foreach ($target in $Sources.Keys | Sort-Object) {
            $source = [IO.File]::ReadAllText($Sources[$target]).Replace("`r`n","`n")
            if ($Engine -eq 'Godot' -and $target -like 'addons/obf/Core/*.cs') {
                $source = "#if TOOLS`n$source`n#endif`n"
            }
            Add-EditorSource $archive $target $source
        }
    } finally { $archive.Dispose() }
    [IO.File]::WriteAllBytes($path, $buffer.ToArray())
    $buffer.Dispose()
    Write-Output $path
}

$upm = 'Packages/com.obframework.editor'
$unityFiles = @{}
$godotFiles = @{}
foreach ($file in Get-ChildItem -LiteralPath $unity -File -Recurse) {
    $relative = $file.FullName.Substring($unity.Length+1).Replace('\','/')
    if ($relative -match '^Editor/.+\.(cs|meta|asmdef)$|^(package\.json|README\.md)(\.meta)?$|^Editor\.meta$') {
        $unityFiles.Add("$upm/$relative", $file.FullName)
    }
}
foreach ($file in Get-ChildItem -LiteralPath $core -File -Filter '*.cs') {
    $unityFiles.Add("$upm/Editor/Core/$($file.Name)", $file.FullName)
    $unityFiles.Add("$upm/Editor/Core/$($file.Name).meta", "$($file.FullName).meta")
    $godotFiles.Add("addons/obf/Core/$($file.Name)", $file.FullName)
}
$unityFiles.Add("$upm/Editor/Core.meta", "$core.meta")
$unityFiles.Add("$upm/Editor/ObfEditorStatus.cs", $status)
$unityFiles.Add("$upm/Editor/ObfEditorStatus.cs.meta", "$status.meta")
$godotFiles.Add('addons/obf/ObfEditorStatus.cs', $status)
foreach ($name in 'addons/obf/plugin.cfg','addons/obf/ObfGodotEditor.cs','addons/obf/ObfGodotUiBridge.cs','obf-ui.example.json') {
    $godotFiles.Add($name, "$godot/$name")
}
$godotDesigner = Join-Path $godot 'addons/obf/Designer'
if (Test-Path -LiteralPath $godotDesigner) {
    foreach ($file in Get-ChildItem -LiteralPath $godotDesigner -File -Filter '*.cs' -Recurse) {
        $relative = $file.FullName.Substring($godot.Length+1).Replace('\','/')
        $godotFiles.Add($relative, $file.FullName)
    }
}

if (![IO.File]::ReadAllText($status).Contains('CommunicationServer')) {
    throw 'Missing editor status transport.'
}
foreach ($name in 'ObfUnityStatus','ObfUiMenus','ObfUiBindingTableWindow','ObfUiGeneration') {
    if (!$unityFiles.ContainsKey("$upm/Editor/$name.cs")) { throw "Missing Unity editor tool $name" }
}
$plugin = [IO.File]::ReadAllText($godotFiles['addons/obf/ObfGodotEditor.cs'])
foreach ($api in 'ISerializationListener','IsPlayingScene()','EditorStatusHost','ObFramework.Plugins.UI.UIViewRegistry','ObfUiDesignerDock') {
    if (!$plugin.Contains($api)) { throw "Godot editor is missing $api" }
}
foreach ($name in 'GodotDesignerModels.cs','GodotDesignerMetadataCodec.cs','GodotDesignerValidator.cs','GodotDesignerCodeGenerator.cs','GodotDesignerBridge.cs','ObfUiDesignerDock.cs') {
    if (!$godotFiles.ContainsKey("addons/obf/Designer/$name")) { throw "Missing Godot designer file $name" }
}
$assembly = Get-Content -Raw -LiteralPath "$unity/Editor/ObFramework.Adapter.Unity.Editor.asmdef" | ConvertFrom-Json
if ($assembly.includePlatforms.Count -ne 1 -or $assembly.includePlatforms[0] -cne 'Editor') {
    throw 'Unity tools must compile only in the editor.'
}
$guids = @{}
foreach ($name in $unityFiles.Keys) {
    if ($name -match '\.(cs|asmdef)$' -and !$unityFiles.ContainsKey("$name.meta")) {
        throw "Missing Unity metadata for $name"
    }
    if ($name.EndsWith('.meta')) {
        if ([IO.File]::ReadAllText($unityFiles[$name]) -notmatch '(?m)^guid: ([a-f0-9]{32})\r?$') {
            throw "Invalid GUID in $name"
        }
        $guids.Add($Matches[1], $name)
    }
}
$OutputDirectory = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
New-EditorArchive Unity $unityFiles
New-EditorArchive Godot $godotFiles
