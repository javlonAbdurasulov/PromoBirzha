#!/bin/sh
# Настройка MinIO при каждом `docker compose up` (повторный запуск ничего не ломает).
# Под root создаём бакет и отдельного пользователя для API. API работает только под ним:
# он может класть, читать и удалять файлы одного бакета — и больше ничего (не меняет политики,
# не создаёт пользователей, не делает бакет публичным). Root дальше нужен только этому скрипту.
set -eu

: "${MINIO_ROOT_USER:?}" "${MINIO_ROOT_PASSWORD:?}" "${MINIO_APP_USER:?}" "${MINIO_APP_PASSWORD:?}" "${MINIO_BUCKET:?}"

tries=0
until mc alias set local http://minio:9000 "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" >/dev/null 2>&1; do
  tries=$((tries + 1))
  if [ "$tries" -ge 60 ]; then
    echo "MinIO не ответил за минуту" >&2
    exit 1
  fi
  sleep 1
done

mc mb --ignore-existing "local/$MINIO_BUCKET"
# Бакет закрытый: файлы отдаются только по подписанным ссылкам после проверки прав в API.
mc anonymous set none "local/$MINIO_BUCKET"

sed "s/__BUCKET__/$MINIO_BUCKET/g" /setup/app-policy.json > /tmp/app-policy.json
mc admin policy create local files-only /tmp/app-policy.json
mc admin user add local "$MINIO_APP_USER" "$MINIO_APP_PASSWORD"
if ! mc admin user info local "$MINIO_APP_USER" | grep -q "files-only"; then
  mc admin policy attach local files-only --user "$MINIO_APP_USER"
fi

echo "MinIO готов: бакет $MINIO_BUCKET, пользователь API $MINIO_APP_USER (только файлы этого бакета)"
