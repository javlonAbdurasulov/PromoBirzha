# Образ для настройки MinIO: клиент mc из бесплатного образа Chainguard + оболочка busybox для скрипта.
# Свой образ нужен потому, что в образе Chainguard нет оболочки, а публичные образы minio/mc удалены (сентябрь 2026).
# busybox с glibc: mc из Chainguard собран под glibc.
FROM cgr.dev/chainguard/minio-client:latest AS mc

FROM busybox:1.37-glibc
COPY --from=mc /usr/bin/mc /usr/bin/mc
COPY setup.sh app-policy.json /setup/
ENTRYPOINT ["sh", "/setup/setup.sh"]
