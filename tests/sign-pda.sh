#!/usr/bin/env bash
# No production certificate or signed APK leaves this isolated directory.
set -euo pipefail
umask 077
folder=$(mktemp -d "$PWD/.local/sign-test-XXXXXXXX")
export MES_PDA_PASSWORD_FILE="$folder/password" MES_PDA_ALIAS=lab MES_PDA_STORE="$folder/test.p12"
trap 'rm -f "$folder"/{password,test.p12,lab.apk,unexpected.apk}; rmdir "$folder"' EXIT
openssl rand -hex 24 >"$MES_PDA_PASSWORD_FILE"
keytool -genkeypair -alias lab -keyalg RSA -keysize 2048 -validity 1 -dname CN=Isolated-MES-Lab \
  -keystore "$MES_PDA_STORE" -storepass:file "$MES_PDA_PASSWORD_FILE" -storetype PKCS12
cert=$(keytool -exportcert -keystore "$MES_PDA_STORE" -alias lab -storepass:file "$MES_PDA_PASSWORD_FILE" | openssl dgst -sha256 | awk '{print $NF}')
apk=android/app/build/outputs/apk/release/app-release-unsigned.apk
digest=$(openssl dgst -sha256 "$apk" | awk '{print $NF}')
bash ops/sign-pda.sh "$apk" "$digest" "$cert" "$folder/lab.apk"
if bash ops/sign-pda.sh "$apk" "$digest" "$(printf '%064d' 0)" "$folder/unexpected.apk";then exit 1;fi
[[ ! -e "$folder/unexpected.apk" ]]
echo '隔离 PDA 测试通过，错误指纹被拒绝'
