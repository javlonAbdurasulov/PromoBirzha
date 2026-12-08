import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockOwnProfile } from '@/mocks/profiles';
import { startSession } from '@/shared/auth';
import type { OwnChannel } from '@/shared/api/types';
import { renderApp } from '@/test/renderApp';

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

async function openCabinet(path = '/blogger', heading = 'Фото и обложка') {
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
