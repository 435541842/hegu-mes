#!/usr/bin/env bash
# Credentials come from the operator's libpq environment / password file.
set -euo pipefail
umask 077
: "${PGDATABASE:?需指定源数据库}" "${MES_BACKUP_DIR:?需指定独立备份目录}"
[[ "$MES_BACKUP_DIR" == /* && -d "$MES_BACKUP_DIR" ]] || { echo "备份目录须事先挂载并使用绝对路径" >&2; exit 1; }
dir=$(mktemp -d "$MES_BACKUP_DIR/mes-$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX")
cd "$dir"
# A backup is only published after the archive is readable and its hash has been recorded.
# Only include factories registered by this group's public hub. Skip unrelated test schemas.
factory_schemas(){
  local registered
  registered=$(psql -XAtqw -v ON_ERROR_STOP=1 -c "select to_regclass('public.group_nodes') is not null") || return 1
  if [[ "$registered" == t ]]; then
    psql -XAtqw -v ON_ERROR_STOP=1 -c "select space from public.group_nodes where space is not null and space<>'public' order by space"
  fi
}
plants=$(factory_schemas)
schemas=(--schema=public)
for plant in $plants; do
  [[ "$plant" =~ ^plant_[a-f0-9]{32}$ ]] || exit 1
  schemas+=("--schema=$plant")
done
if [[ -n "${MES_PG_SNAPSHOT:-}" ]]; then
  [[ "$MES_PG_SNAPSHOT" =~ ^[0-9A-Fa-f-]+$ ]] || exit 1
  schemas+=("--snapshot=$MES_PG_SNAPSHOT")
fi
pg_dump -w -Fc "${schemas[@]}" --strict-names --no-privileges --file=mes.dump.part
verified=$(factory_schemas)
[[ "$plants" == "$verified" ]] || { echo "备份期间工厂目录变化，请重新备份" >&2;exit 1; }
pg_restore --list mes.dump.part > contents
grep -q 'TABLE DATA public events ' contents
grep -q 'TABLE DATA public users ' contents
for plant in $plants; do
  grep -q "TABLE DATA $plant group_identity " contents
  grep -q "TABLE DATA $plant events " contents
done
mv mes.dump.part mes.dump
if command -v sha256sum >/dev/null; then sha256sum mes.dump > SHA256.part; else shasum -a 256 mes.dump > SHA256.part; fi
mv SHA256.part SHA256
printf '%s\n' "$dir"
