#!/usr/bin/env bash
# Run on the authorised offline signing machine. Password values do not enter command arguments.
set -euo pipefail
umask 077
[[ $# == 4 ]] || { echo '用法 bash sign-pda.sh 未签名APK 可信APK摘要 预期证书SHA256 输出APK' >&2; exit 2; }
: "${ANDROID_HOME:?需要 Android SDK}" "${MES_PDA_STORE:?需要签名库路径}" "${MES_PDA_ALIAS:?需要签名别名}" "${MES_PDA_PASSWORD_FILE:?需要密码文件路径}"
input=$1
expected=$2
certificate=$3
output=$4
[[ -f "$input" && ! -L "$input" && ! -e "$output" && ! -L "$output" && "$output" == *.apk ]] || exit 2
[[ "$expected" =~ ^[a-f0-9]{64}$ && "$certificate" =~ ^[a-f0-9]{64}$ ]] || exit 2
tools="$ANDROID_HOME/build-tools/34.0.0"
temp=$(mktemp -d "$(dirname "$output")/.pda-XXXXXXXX")
trap 'rm -f "$temp"/{input.apk,result.apk,result.apk.idsig,verified}; rmdir "$temp"' EXIT
cp "$input" "$temp/input.apk"
python3 -B - "$temp/input.apk" "$expected" "$MES_PDA_PASSWORD_FILE" "${MES_PDA_KEY_PASSWORD_FILE:-$MES_PDA_PASSWORD_FILE}" <<'PY'
import hashlib,sys,os,stat
from pathlib import Path
if hashlib.sha256(Path(sys.argv[1]).read_bytes()).hexdigest()!=sys.argv[2]:
    sys.exit("APK 与受信发布清单不一致")
for name in sys.argv[3:]:
    f=os.lstat(name)
    if not stat.S_ISREG(f.st_mode) or f.st_uid!=os.geteuid() or f.st_mode&0o077:
        sys.exit("密码须使用仅当前账户可读的普通文件")
PY
"$tools/zipalign" -c 4 "$temp/input.apk"
if "$tools/apksigner" verify "$temp/input.apk" >/dev/null 2>&1; then echo '拒绝重复签名' >&2; exit 1; fi
key_args=()
if [[ -n "${MES_PDA_KEY_PASSWORD_FILE:-}" && "$MES_PDA_KEY_PASSWORD_FILE" != "$MES_PDA_PASSWORD_FILE" ]]; then
  key_args=(--key-pass "file:$MES_PDA_KEY_PASSWORD_FILE")
fi
"$tools/apksigner" sign --ks "$MES_PDA_STORE" --ks-key-alias "$MES_PDA_ALIAS" \
  --ks-pass "file:$MES_PDA_PASSWORD_FILE" ${key_args[@]+"${key_args[@]}"} \
  --v4-signing-enabled false --out "$temp/result.apk" "$temp/input.apk"
"$tools/apksigner" verify --verbose --print-certs "$temp/result.apk" > "$temp/verified"
[[ $(grep -c 'certificate SHA-256 digest:' "$temp/verified") == 1 ]]
grep -Fxq "Signer #1 certificate SHA-256 digest: $certificate" "$temp/verified" || { echo '签名证书指纹与批准记录不符' >&2; exit 1; }
"$tools/zipalign" -c 4 "$temp/result.apk"
ln "$temp/result.apk" "$output"
echo 'PDA 签名、证书和对齐检查通过'
