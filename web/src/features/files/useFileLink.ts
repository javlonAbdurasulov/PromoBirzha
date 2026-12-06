import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { MouseEvent } from 'react';
import { fileKeys, filesApi } from './filesApi';

/** Ссылка живёт 5 минут; берём новую чуть раньше, чтобы клик не попал на истёкшую. */
const FRESH_MS = 4 * 60_000;
const MARGIN_MS = 30_000;

/**
 * Короткая ссылка на закрытый файл (скриншоты, вложения). Для <img> и <video>: они не умеют передавать токен входа.
 * open — для ссылок «Открыть»: если ссылка вот-вот истечёт, открываем вкладку сразу (иначе браузер заблокирует
 * всплывающее окно после ожидания) и подставляем свежий адрес, когда он придёт.
 */
export function useFileLink(fileId: string, { download = false, enabled = true }: { download?: boolean; enabled?: boolean } = {}) {
  const queryClient = useQueryClient();
  const link = useQuery({
    queryKey: fileKeys.link(fileId, download),
    queryFn: () => filesApi.link(fileId, download),
    enabled,
    staleTime: FRESH_MS,
    gcTime: FRESH_MS,
    refetchInterval: FRESH_MS,
    retry: 1,
  });

  const open = (event: MouseEvent<HTMLAnchorElement>) => {
    const expiresAt = link.data ? new Date(link.data.expiresAt).getTime() : 0;
    if (expiresAt - Date.now() > MARGIN_MS) return;
    event.preventDefault();
    const tab = window.open('', '_blank');
    if (tab) tab.opener = null;
    void queryClient
      .fetchQuery({ queryKey: fileKeys.link(fileId, download), queryFn: () => filesApi.link(fileId, download), staleTime: 0 })
      .then((fresh) => {
        if (tab) tab.location.href = fresh.url;
        else window.location.href = fresh.url;
      })
      .catch(() => tab?.close());
  };

  return { url: link.data?.url ?? null, isError: link.isError, isPending: link.isPending && enabled, open };
}
