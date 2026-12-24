import { http, HttpResponse } from 'msw';
import { checkFile, contentTypeOf } from '@/features/files/filePolicy';
import type { components } from '@/shared/api/schema';
import { caller, json, problem, str, unauthorized } from './auth';

/**
 * Заглушки файлов: начало загрузки, «хранилище» по адресу /mock-storage/{id}, «готово», проверка, ссылки.
 * Проверка занимает один опрос; файл с «virus» в имени антивирус «находит» — так видно отказ.
 * Состояние в памяти; resetFileMocks() — между тестами.
 */
type S = components['schemas'];
type Purpose = S['FilePurposeCode'];

interface MockFile {
  info: S['FileResponse'];
  ownerUserId: string;
  bytes: number | null;
  /** Что положили в «хранилище» — чтобы в режиме заглушек видеть свою картинку. */
  blob: Blob | null;
  polls: number;
  /** Где использован: аватар, сообщение, заявка. Повторно прикрепить нельзя. */
  usedBy: string | null;
}

let files = new Map<string, MockFile>();
let counter = 0;

const newId = () => `0190f7a4-5555-7000-8000-${String(++counter).padStart(12, '0')}`;
export const contentUrl = (fileId: string) => `/api/files/${fileId}/content`;

/** Картинка-заглушка для просмотра в браузере: настоящих байтов у демо-файлов нет. */
const PLACEHOLDER = `<svg xmlns="http://www.w3.org/2000/svg" width="640" height="400" viewBox="0 0 640 400">
<rect width="640" height="400" fill="#edf2ef"/><rect x="40" y="40" width="560" height="320" rx="18" fill="#fafcfb" stroke="#c9d6d1"/>
<rect x="80" y="250" width="50" height="70" fill="#0b7a72"/><rect x="150" y="200" width="50" height="120" fill="#0b7a72"/>
<rect x="220" y="160" width="50" height="160" fill="#0b7a72"/><rect x="290" y="210" width="50" height="110" fill="#e8a33c"/>
<text x="80" y="110" font-family="sans-serif" font-size="28" fill="#17203d">Статистика: 12 400 просмотров</text></svg>`;

export function resetFileMocks(): void {
  files = new Map();
  counter = 0;
}

/** Для заглушек и тестов: проверенный файл, как будто уже загружен. */
export function seedReadyFile(ownerUserId: string, purpose: Purpose, fileName: string, contentType: string, size = 240_000): string {
  const id = newId();
  files.set(id, {
    ownerUserId,
    bytes: size,
    blob: null,
    polls: 0,
    usedBy: null,
    info: {
      id,
      purpose,
      fileName,
      contentType,
      size,
      status: 'ready',
      rejectReason: null,
      rejectMessage: null,
      url: contentUrl(id),
      createdAt: new Date().toISOString(),
    },
  });
  return id;
}

export function attachmentOf(fileId: string): S['AttachmentResponse'] | null {
  const file = files.get(fileId);
  if (!file) return null;
  const { id, fileName, contentType, size } = file.info;
  return { id, fileName, contentType, size, url: contentUrl(id) };
}

/**
 * Прикрепить файлы к чему-то (как сервер): свои, проверенные, нужного назначения, ещё не использованные.
 * Ответ-ошибка или null — всё в порядке, файлы помечены использованными.
 */
export function attachFiles(userId: string, fileIds: string[], purpose: Purpose, target: string): Response | null {
  for (const fileId of fileIds) {
    const file = files.get(fileId);
    if (!file || file.ownerUserId !== userId) return problem(404, 'file.not_found', 'Файл не найден.');
    if (file.info.status !== 'ready') return problem(409, 'file.not_ready', 'Файл ещё проверяется или не прошёл проверку.');
    if (file.info.purpose !== purpose) return problem(400, 'file.wrong_purpose', 'Этот файл загружен для другого места.');
    if (file.usedBy && file.usedBy !== target) {
      return problem(409, 'file.already_used', 'Этот файл уже прикреплён в другом месте. Загрузите его заново.');
    }
  }
  for (const fileId of fileIds) {
    const file = files.get(fileId);
    if (file) file.usedBy = target;
  }
  return null;
}

const MAY_UPLOAD: Record<Purpose, string[]> = {
  avatar: ['blogger'],
  cover: ['blogger'],
  statsProof: ['blogger'],
  companyLogo: ['company'],
  chatAttachment: ['blogger', 'company'],
  portfolioCover: ['blogger'],
  gallery: ['blogger'],
  introVideo: ['blogger'],
  reportProof: ['blogger'],
};

const notFound = () => problem(404, 'file.not_found', 'Файл не найден.');
const storageUrl = (request: Request, fileId: string) => `${new URL(request.url).origin}/mock-storage/${fileId}`;
const inMinutes = (minutes: number) => new Date(Date.now() + minutes * 60_000).toISOString();

export const fileHandlers = [
  http.post('/api/files', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = await json(request);
    const purpose = str(body['purpose']) as Purpose;
    if (!(purpose in MAY_UPLOAD)) return problem(400, 'file.purpose_invalid', 'Неизвестно, для чего этот файл.');
    if (!MAY_UPLOAD[purpose].includes(who.user.me.role)) {
      return problem(403, 'file.purpose_forbidden', 'Такой файл может загрузить только владелец профиля нужного типа.');
    }
    const fileName = str(body['fileName']);
    const contentType = str(body['contentType']);
    const size = Number(body['size']);
    const invalid = checkFile(purpose, { name: fileName, type: contentType, size });
    if (invalid) return problem(400, 'file.type_not_allowed', invalid);

    const id = newId();
    files.set(id, {
      ownerUserId: who.user.me.id,
      bytes: null,
      blob: null,
      polls: 0,
      usedBy: null,
      info: {
        id,
        purpose,
        fileName,
        contentType: contentTypeOf({ name: fileName, type: contentType }),
        size,
        status: 'awaitingUpload',
        rejectReason: null,
        rejectMessage: null,
        url: null,
        createdAt: new Date().toISOString(),
      },
    });
    const started: S['StartUploadResponse'] = {
      id,
      uploadUrl: storageUrl(request, id),
      uploadHeaders: { 'Content-Type': contentType },
      expiresAt: inMinutes(15),
      maxSize: size,
    };
    return HttpResponse.json(started, { status: 201 });
  }),

  http.put('/mock-storage/:fileId', async ({ request, params }) => {
    const file = files.get(str(params['fileId']));
    if (!file) return new HttpResponse(null, { status: 404 });
    file.blob = await request.blob();
    file.bytes = file.blob.size;
    return new HttpResponse(null, { status: 200 });
  }),

  http.get('/mock-storage/:fileId', ({ params }) => {
    const file = files.get(str(params['fileId']));
    if (!file) return new HttpResponse(null, { status: 404 });
    if (file.blob) return new HttpResponse(file.blob, { headers: { 'Content-Type': file.info.contentType } });
    return new HttpResponse(PLACEHOLDER, { headers: { 'Content-Type': 'image/svg+xml' } });
  }),

  http.post('/api/files/:fileId/complete', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const file = files.get(str(params['fileId']));
    if (!file || file.ownerUserId !== who.user.me.id) return notFound();
    if (file.info.status === 'awaitingUpload') {
      if (file.bytes === null) {
        return problem(409, 'file.not_uploaded', 'Файл ещё не загружен. Загрузите его по выданной ссылке и повторите.');
      }
      file.info = { ...file.info, status: 'scanning' };
    }
    return HttpResponse.json(file.info);
  }),

  http.get('/api/files/:fileId', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const file = files.get(str(params['fileId']));
    if (!file || file.ownerUserId !== who.user.me.id) return notFound();
    if (file.info.status === 'scanning' && ++file.polls >= 1) {
      file.info = /virus/i.test(file.info.fileName)
        ? {
            ...file.info,
            status: 'rejected',
            rejectReason: 'file.infected',
            rejectMessage: 'Антивирус нашёл в файле угрозу. Такой файл принять нельзя.',
          }
        : { ...file.info, status: 'ready', url: contentUrl(file.info.id) };
    }
    return HttpResponse.json(file.info);
  }),

  http.get('/api/files/:fileId/link', ({ request, params }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const file = files.get(str(params['fileId']));
    if (!file || file.info.status !== 'ready') return notFound();
    const link: S['FileLinkResponse'] = { url: storageUrl(request, file.info.id), expiresAt: inMinutes(5) };
    return HttpResponse.json(link);
  }),

  http.get('/api/files/:fileId/content', ({ request, params }) => {
    const file = files.get(str(params['fileId']));
    if (!file || file.info.status !== 'ready') return notFound();
    return new HttpResponse(null, { status: 302, headers: { Location: storageUrl(request, file.info.id) } });
  }),
];
