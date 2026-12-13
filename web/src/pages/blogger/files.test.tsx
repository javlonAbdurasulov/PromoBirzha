import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockOwnProfile } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import type { OwnChannel } from '@/shared/api/types';
import { renderApp } from '@/test/renderApp';

// Длину видео в jsdom не прочитать — подменяем: сколько секунд «длится» выбранное видео.
const video = vi.hoisted(() => ({ seconds: 12 as number | null }));
vi.mock('@/features/files/filePolicy', async (original) => ({
  ...(await original<typeof import('@/features/files/filePolicy')>()),
  videoDuration: () => Promise.resolve(video.seconds),
}));

const BLOGGER_ID = '0190f7a4-0000-7000-8000-000000000001';
const WAIT = { timeout: 4000 };

const png = (name: string, size = 2048) => new File([new Uint8Array(size)], name, { type: 'image/png' });

function channel(ownership: OwnChannel['ownership']['status'], patch: Partial<OwnChannel> = {}): OwnChannel {
  return {
    id: '0190f7a4-4444-7000-8000-000000000001',
    platform: 'telegram',
    handle: 'aziz_tech',
    url: 'https://t.me/aziz_tech',
    adsAllowed: true,
    stats: {
      subscribers: 15000,
      averageViews: 4200,
      statsPeriodDays: 30,
      statsPostsCount: 20,
      statsUpdatedAt: new Date().toISOString(),
      statsLevel: 'declared',
    },
    ownership: { status: ownership, code: 'PB-AAAA11', requestedAt: null, rejectReason: null },
    prices: [],
    latestStatsReview: null,
    ...patch,
  };
}

async function openCabinet(path = '/blogger', heading = 'Фото, галерея и видео') {
  mockSignedIn('blogger@example.com');
  await startSession();
  renderApp(path);
  return screen.findByRole('heading', { name: heading });
}

const openChannels = () => openCabinet('/blogger/channels', 'Площадки и цены');

describe('фото профиля и обложка', () => {
  it('фото загружается, проверяется и встаёт в профиль', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID);
    const media = (await openCabinet()).closest<HTMLElement>('.cabinet__section');
    if (!media) throw new Error('Нет раздела фото');
    expect(within(media).getByText('АР')).toBeInTheDocument();

    await user.upload(screen.getByLabelText('Фото профиля: выбрать файл'), png('me.png'));

    expect(await screen.findByText('Фото профиля обновлено.', undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Фото профиля: текущая' })).toHaveAttribute('src', expect.stringMatching(/^\/api\/files\/.+\/content$/));
    expect(screen.getByRole('button', { name: 'Заменить' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Убрать: фото профиля' }));
    expect(await screen.findByText('Фото профиля убрано.')).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: 'Фото профиля: текущая' })).not.toBeInTheDocument();
  });

  it('неподходящий файл не уходит на сервер, заражённый — отклоняется проверкой', async () => {
    const user = userEvent.setup({ applyAccept: false });
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();

    await user.upload(screen.getByLabelText('Обложка: выбрать файл'), new File(['%PDF-1.7'], 'brief.pdf', { type: 'application/pdf' }));
    expect(await screen.findByText('«brief.pdf» — такой файл сюда не подходит. Можно: JPG, PNG или WebP до 8 МБ.')).toBeInTheDocument();

    await user.upload(screen.getByLabelText('Обложка: выбрать файл'), png('virus.png'));
    expect(await screen.findByText('Антивирус нашёл в файле угрозу. Такой файл принять нельзя.', undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: 'Обложка: текущая' })).toBeNull();
  });
});

describe('галерея и видео-визитка', () => {
  it('картинки встают в галерею по очереди, их можно переставить и убрать', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();

    await user.upload(screen.getByLabelText('Галерея: выбрать картинки'), [png('feed.png'), png('story.png')]);
    await waitFor(() => expect(screen.getAllByRole('img', { name: /^Картинка \d из галереи$/ })).toHaveLength(2), WAIT);
    const [first, second] = screen.getAllByRole('img', { name: /^Картинка \d из галереи$/ }).map((img) => img.getAttribute('src'));

    await user.click(screen.getByRole('button', { name: 'Сдвинуть картинку 2 левее' }));
    await waitFor(() => expect(screen.getByRole('img', { name: 'Картинка 1 из галереи' })).toHaveAttribute('src', second ?? ''));

    await user.click(screen.getByRole('button', { name: 'Убрать картинку 1' }));
    expect(await screen.findByText('Картинка убрана из галереи.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getAllByRole('img', { name: /^Картинка \d из галереи$/ })).toHaveLength(1));
    expect(screen.getByRole('img', { name: 'Картинка 1 из галереи' })).toHaveAttribute('src', first ?? '');
  });

  it('видео-визитка: только MP4, после проверки — в профиле с плеером', async () => {
    const user = userEvent.setup({ applyAccept: false });
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();

    await user.upload(screen.getByLabelText('Видео-визитка: выбрать файл'), png('me.png'));
    expect(await screen.findByText('«me.png» — такой файл сюда не подходит. Можно: MP4 до 50 МБ.')).toBeInTheDocument();

    const mp4 = (name: string) => new File([new Uint8Array(4096)], name, { type: 'video/mp4' });
    video.seconds = 45;
    await user.upload(screen.getByLabelText('Видео-визитка: выбрать файл'), mp4('long.mp4'));
    expect(await screen.findByText('Видео длится 45 секунд, а можно до 30. Обрежьте его и загрузите снова.')).toBeInTheDocument();

    video.seconds = 12;
    await user.upload(screen.getByLabelText('Видео-визитка: выбрать файл'), mp4('hello.mp4'));
    expect(await screen.findByText('Видео-визитка в профиле.', undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByLabelText('Ваша видео-визитка')).toHaveAttribute('preload', 'none');
    await user.click(screen.getByRole('button', { name: 'Убрать видео' }));
    expect(await screen.findByText('Видео-визитка убрана.')).toBeInTheDocument();
  });
});

describe('аудитория площадки', () => {
  it('со слов блогера: проверка сумм, сохранение и сверка в заявке на охваты', async () => {
    const user = userEvent.setup();
    let review: Record<string, unknown> | null = null;
    mockOwnProfile(BLOGGER_ID, { channels: [channel('verified')] });
    await openChannels();

    await user.click(await screen.findByRole('button', { name: 'Указать аудиторию' }));
    await user.type(screen.getByLabelText('Женщин, %'), '64');
    for (const [group, value] of [['13–17', '3'], ['18–24', '31'], ['25–34', '40'], ['35–44', '18'], ['45+', '1']] as const) {
      await user.type(screen.getByLabelText(group), value);
    }
    await user.click(screen.getByRole('button', { name: 'Сохранить аудиторию' }));
    expect(screen.getByText('Возраст: в сумме должно быть около 100 %, сейчас 93 %.')).toBeInTheDocument();

    await user.clear(screen.getByLabelText('45+'));
    await user.type(screen.getByLabelText('45+'), '8');
    await user.click(screen.getByRole('button', { name: 'Добавить город' }));
    await user.type(screen.getByLabelText('Город 1'), 'Ташкент');
    await user.type(screen.getByLabelText('Доля, % (город 1)'), '62');
    await user.click(screen.getByRole('button', { name: 'Сохранить аудиторию' }));

    expect(await screen.findByText(/Аудитория сохранена/)).toBeInTheDocument();
    expect(screen.getByText('— со слов блогера')).toBeInTheDocument();
    expect(screen.getByText('женщины 64 %, мужчины 36 %')).toBeInTheDocument();

    // В заявке на проверку охватов аудиторию можно отдать модератору на сверку — по умолчанию да.
    server.events.on('request:start', async ({ request }) => {
      if (request.method === 'POST' && request.url.endsWith('/stats-reviews')) review = (await request.clone().json()) as Record<string, unknown>;
    });
    await user.click(screen.getByRole('button', { name: 'Подтвердить охваты скриншотами' }));
    expect(screen.getByRole('checkbox', { name: /видна и аудитория/ })).toBeChecked();
    await user.upload(screen.getByLabelText('Выбрать скриншоты или видео'), png('stats.png'));
    await waitFor(() => expect(screen.getByText(/Готово/)).toBeInTheDocument(), WAIT);
    await user.click(screen.getByRole('button', { name: 'Отправить на проверку' }));
    expect(await screen.findByText(/Охваты на проверке у модератора/)).toBeInTheDocument();
    await waitFor(() => expect(review?.['audience']).toEqual({ femalePercent: 64, ages: [3, 31, 40, 18, 8], cities: [{ name: 'Ташкент', percent: 62 }] }));
    server.events.removeAllListeners();
  });
});

describe('охваты по скриншотам', () => {
  it('без подтверждённого аккаунта отправить нельзя — объясняем почему', async () => {
    mockOwnProfile(BLOGGER_ID, { channels: [channel('unverified')] });
    await openChannels();
    expect(screen.getByText(/Подтвердить охваты скриншотами можно после того/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Подтвердить охваты скриншотами' })).not.toBeInTheDocument();
  });

  it('блогер присылает скриншоты — площадка ждёт проверки модератора', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID, { channels: [channel('verified')] });
    await openChannels();

    await user.click(screen.getByRole('button', { name: 'Подтвердить охваты скриншотами' }));
    const form = screen.getByRole('form', { name: 'Подтвердить охваты скриншотами' });
    expect(within(form).getByLabelText('Средние просмотры')).toHaveValue('4200');

    // Без файлов не отправить.
    await user.click(within(form).getByRole('button', { name: 'Отправить на проверку' }));
    expect(await within(form).findByText('Добавьте хотя бы один скриншот статистики или запись экрана.')).toBeInTheDocument();

    await user.clear(within(form).getByLabelText('Средние просмотры'));
    await user.type(within(form).getByLabelText('Средние просмотры'), '4600');
    await user.upload(within(form).getByLabelText('Выбрать скриншоты или видео'), [png('stats-1.png'), png('stats-2.png')]);
    const files = within(form).getByRole('list', { name: 'Файлы для проверки' });
    await waitFor(() => expect(within(files).getAllByText(/Готово/)).toHaveLength(2), WAIT);

    await user.click(within(form).getByRole('button', { name: 'Отправить на проверку' }));
    expect(await screen.findByText(/Охваты на проверке у модератора: 2 файла/)).toBeInTheDocument();
  });
});
