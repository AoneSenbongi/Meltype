# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Yukishiro

# Zenzai を配布物に同梱するために、llama.cpp の llama-server (CPU 版) と zenz のモデルを取ってきて native\zenzai\bin に置く (issue #1120)。
# 版とハッシュは .env で固定する。ハッシュが合わなければ止める (取ってきたものを確かめずに配らない)。
# Build-Package.ps1 は native\zenzai\bin があれば app\zenzai に同梱する。
param([string]$OutDir = (Join-Path $PSScriptRoot 'bin'))

& (Join-Path $PSScriptRoot '../Install-AssistBundle.ps1') -Name Zenzai -OutDir $OutDir
