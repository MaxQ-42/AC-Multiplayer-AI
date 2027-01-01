param([string]$Engine = "$PSScriptRoot\engine", [string]$Name='NJFormation')
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.CSharp.dll"
$tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText("$PSScriptRoot\$Name.cs"))
$refList = [System.Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach ($file in Get-ChildItem -LiteralPath $Engine -Filter '*.dll') {
    try { [void][Reflection.AssemblyName]::GetAssemblyName($file.FullName) } catch { continue }
    $refList.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($file.FullName))
}
$opts=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true)
$comp=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($Name, [Microsoft.CodeAnalysis.SyntaxTree[]]@($tree,[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText("$PSScriptRoot\NJAttack.cs"))), $refList,$opts)
$mem=[IO.MemoryStream]::new()
try {
    $result=$comp.Emit($mem)
    $result.Diagnostics | ForEach-Object { $_.ToString() }
    if (!$result.Success) { throw 'Compilation failed' }
    [IO.File]::WriteAllBytes("$PSScriptRoot\$Name.dll",$mem.ToArray())
} finally { $mem.Dispose() }