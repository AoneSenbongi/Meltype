# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Yukishiro

# Nazuna を配布物に同梱するために、llama.cpp の共有ライブラリ (llama.dll 等、CPU 版) と Nazuna のモデルを取ってきて native\nazuna\bin に置く。
# 版とハッシュは .env で固定する。ハッシュが合わなければ止める (取ってきたものを確かめずに配らない)。
# Build-Package.ps1 は native\nazuna\bin があれば app\nazuna に同梱する。
param([string]$OutDir = (Join-Path $PSScriptRoot 'bin'))

& (Join-Path $PSScriptRoot '../Install-AssistBundle.ps1') -Name Nazuna -OutDir $OutDir
