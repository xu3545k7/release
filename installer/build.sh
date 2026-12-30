#!/bin/sh
# 編 NosMania 安裝器。不需要安裝任何東西：Windows 自己就帶著 C# 編譯器。
# csc（.NET Framework 版）照系統 codepage 讀沒有 BOM 的檔，中文會變亂碼，所以先補 BOM。
set -e
cd "$(dirname "$0")"

python -I -c "
import io
p='Setup.cs'
b=io.open(p,'rb').read()
if not b.startswith(b'\xef\xbb\xbf'):
    io.open(p,'wb').write(b'\xef\xbb\xbf'+b)
"

CSC="C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
"$CSC" -nologo -target:winexe -optimize+ -platform:anycpu \
  -win32manifest:app.manifest \
  -out:"NosMania Setup.exe" \
  -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
  -r:System.Net.Http.dll -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll \
  Setup.cs 2>&1 | grep -vE '^$|only supports language|see http|Copyright|Compiler version|^for C# 5' || true

ls -l "NosMania Setup.exe"
