import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { FileLink, FilePurpose, StartUpload, StoredFileInfo } from '@/shared/api/types';

const path = (fileId: string) => ({ params: { path: { fileId } } });

export const fileKeys = {
  link: (fileId: string, download: boolean) => ['files', fileId, 'link', download] as const,
};

/**
 * Файлы: начать загрузку → положить файл в хранилище по выданной ссылке (putFile) → сообщить «готово» →
 * дождаться проверки. Закрытые файлы показываем по короткой ссылке из link: картинка и видео не передают токен входа.
 */
export const filesApi = {
  start: async (purpose: FilePurpose, fileName: string, contentType: string, size: number): Promise<StartUpload> =>
    required((await api.POST('/api/files', { body: { purpose, fileName, contentType, size } })).data),

  complete: async (fileId: string): Promise<StoredFileInfo> =>
    required((await api.POST('/api/files/{fileId}/complete', path(fileId))).data),

  get: async (fileId: string): Promise<StoredFileInfo> => required((await api.GET('/api/files/{fileId}', path(fileId))).data),

  link: async (fileId: string, download = false): Promise<FileLink> =>
    required(
      (await api.GET('/api/files/{fileId}/link', { params: { path: { fileId }, query: download ? { download: true } : {} } })).data,
    ),
};
