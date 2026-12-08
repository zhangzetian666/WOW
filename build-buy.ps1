param([string]$PythonDirectory = "$PSScriptRoot\.tools\python313",[switch]$Package)
$ErrorActionPreference='Stop'
if (!(Test-Path "$PythonDirectory\python.exe")) { throw 'Specify -PythonDirectory with a Windows embeddable Python 3.13 distribution.' }
$env:PYTHONPATH="$PSScriptRoot\buy"
Push-Location "$PSScriptRoot\buy"
try { & "$PythonDirectory\python.exe" -c "import sys; sys.path.insert(0, '.'); import test_engine,unittest; r=unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromModule(test_engine)); sys.exit(not r.wasSuccessful())"; if ($LASTEXITCODE -ne 0) { throw 'BUY tests failed' } } finally { Pop-Location }
$destination="$PSScriptRoot\dist\WoWBuy"
New-Item -ItemType Directory -Force "$destination\python" | Out-Null
$compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:winexe /langversion:5 /optimize+ "/out:$destination\WoWBuy.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Web.Extensions.dll "$PSScriptRoot\buy\BuyClient.cs"
if ($LASTEXITCODE -ne 0) { throw 'BUY C# build failed' }
Copy-Item "$PythonDirectory\*" "$destination\python" -Force
Copy-Item "$PSScriptRoot\buy\engine.py" $destination -Force
Copy-Item "$PSScriptRoot\buy\README.md" $destination -Force
Copy-Item "$PSScriptRoot\buy\addon" $destination -Recurse -Force
if ($Package) { Compress-Archive -Path "$destination\*" -DestinationPath "$PSScriptRoot\dist\WoWBuy-1.0.0.zip" -Force }
Write-Output 'BUY_BUILD_OK'
