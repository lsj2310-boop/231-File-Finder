#!/bin/sh
set -e
cd "$(dirname "$0")"
mkdir -p out
mcs -target:winexe -platform:anycpu -optimize+ -codepage:utf8 -sdk:4.5 \
  -win32icon:app.ico -out:"out/231FileFinder.exe" \
  -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Xml.dll -r:System.IO.Compression.dll \
  src/*.cs
