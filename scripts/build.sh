#!/usr/bin/env bash
# Run in WSL. WPF needs the Windows .NET Framework compiler and reference assemblies.
set -euo pipefail
cd -- "$(dirname -- "$0")/.."
framework=/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319
if [[ ! -f "$framework/csc.exe" || ! -f "$framework/WPF/PresentationFramework.dll" ]]; then
    echo "找不到 Windows .NET Framework 4.x 编译器或 WPF，请检查 WSL 的 /mnt/c 挂载。" >&2
    exit 1
fi

stage=$(mktemp -d .build-XXXXXXXX)
cleanup() {
    rm -f -- "$stage/BalatroAssistant.exe" "$stage/DesktopTests.exe"
    rmdir -- "$stage"
}
trap cleanup EXIT
compile() {
    "$framework/csc.exe" /nologo /utf8output /codepage:65001 /optimize+ "$@" </dev/null
}
references=()
for lib in WindowsBase PresentationFramework PresentationCore; do
    references+=("/reference:$(wslpath -w "$framework/WPF/$lib.dll")")
done

compile /target:winexe "/out:$stage\BalatroAssistant.exe" \
    '/win32icon:desktop\app.ico' \
    '/win32manifest:desktop\app.manifest' \
    /reference:System.Web.Extensions.dll /reference:System.Xaml.dll \
    /reference:System.IO.Compression.dll \
    /reference:System.Drawing.dll /reference:System.Windows.Forms.dll \
    "${references[@]}" '/resource:data\gamedata.json,gamedata.json' \
    '/resource:desktop\app.ico,app.ico' \
    '/resource:LICENSE,LICENSE' '/resource:vendor\lovely\LICENSE,lovely-LICENSE' \
    '/resource:mod\SeedHistory\lovely.toml,lovely.toml' \
    '/resource:vendor\lovely\lovely-x86_64-pc-windows-msvc.zip,lovely-win.zip' \
    'desktop\AssemblyInfo.cs' 'desktop\Program.cs' 'desktop\MainWindow.cs' 'desktop\BalatroEngine.cs' 'desktop\DrawPredictor.cs' 'desktop\ModInstaller.cs' 'desktop\WindowDocker.cs'
compile /target:exe "/out:$stage\DesktopTests.exe" \
    "/reference:$stage\BalatroAssistant.exe" 'tests\DesktopTests.cs'
chmod +x "$stage/"*.exe
"./$stage/DesktopTests.exe" </dev/null
mv -f -- "$stage/BalatroAssistant.exe" BalatroAssistant.exe
echo "已生成 $PWD/BalatroAssistant.exe"
