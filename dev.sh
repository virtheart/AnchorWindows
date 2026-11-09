#!/bin/bash
# 构建 + 部署 + 启动 Windows 版 Anchor（Parallels 虚拟机 "Windows 11"）。
# 输出目录必须是客机本地 NTFS：共享目录 PrlSF 不支持松散 MSIX 注册。
set -uo pipefail

VM="Windows 11"
MSBUILD='C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\arm64\MSBuild.exe'
PROJ='C:\Mac\Home\Desktop\AnchorProjects\AnchorWindows\AnchorWindows.csproj'
OUT='C:\Build\AnchorDev\\'

echo "== 停止旧实例"
prlctl exec "$VM" cmd /c 'taskkill /IM AnchorWindows.exe /F' 2>&1 | grep -a "PID" || true

echo "== 构建"
build_out=$(prlctl exec "$VM" cmd /c "\"$MSBUILD\" \"$PROJ\" /restore /t:Build /p:Platform=ARM64 /p:Configuration=Debug \"/p:OutDir=$OUT\" /v:m /nologo" 2>&1)
echo "$build_out" | tail -3
if echo "$build_out" | grep -q " error "; then
    echo "构建失败"
    exit 1
fi

echo "== 注册并启动"
ENC=$(python3 -c "
import base64
ps = 'Start-ScheduledTask -TaskName \'AnchorDev\'; Start-Sleep -Seconds 8'
print(base64.b64encode(ps.encode('utf-16-le')).decode())")
prlctl exec "$VM" powershell -NoProfile -EncodedCommand "$ENC" >/dev/null 2>&1

echo "== 启动日志"
prlctl exec "$VM" cmd /c 'type C:\Temp\anchor_boot.log' 2>&1 | tail -8
