import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockOwnProfile } from '@/mocks/profiles';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

const BLOGGER_ID = '0190f7a4-0000-7000-8000-000000000001';

const telegram = {
  id: '0190f7a4-3333-7000-8000-0000000000c1',
  platform: 'telegram' as const,
  handle: 'aziz_tech',
  url: 'https://t.me/aziz_tech',
  adsAllowed: true,
  stats: { subscribers: 48000, averageViews: 12000, statsPeriodDays: 30, statsPostsCount: 20, statsUpdatedAt: new Date().toISOString(), statsLevel: 'declared' as const },
  ownership: { status: 'unverified' as const, code: 'PB-AAAAAA', requestedAt: null, rejectReason: null },
  prices: [
    { format: 'post' as const, price: { amount: '100000000', currency: 'UZS' }, pinHours: 24, keepDays: 7, note: null, dailyLimit: 1 },
  ],
};

async function openStats() {
  mockSignedIn('blogger@example.com');
  await startSession();
  return renderApp('/blogger/stats');
}

describe('статистика блогера', () => {
  it('интерес за неделю, место в каталоге, уровень, значки и что добавить в профиль', async () => {
    mockOwnProfile(BLOGGER_ID, { channels: [telegram] });
    await openStats();

    const interest = await screen.findByRole('region', { name: 'Интерес к профилю за 7 дней' });
    expect(within(interest).getByText('34')).toBeInTheDocument();
    expect(within(interest).getByText('посетителя профиля')).toBeInTheDocument();
    expect(within(interest).getByText('показов в поиске')).toBeInTheDocument();

    const place = screen.getByRole('region', { name: 'Место в каталоге' });
    expect(within(place).getByText('12-е')).toBeInTheDocument();
    expect(within(place).getByText(/Это 1-я страница каталога/)).toBeInTheDocument();
    expect(within(place).getByText(/В тематике «Технологии»/)).toBeInTheDocument();

    const level = screen.getByRole('region', { name: 'Уровень: Опытный' });
    expect(within(level).getByText(/До уровня «Профи»: ещё 11 сделок/)).toBeInTheDocument();

    const badges = screen.getByRole('region', { name: 'Значки' });
    expect(within(badges).getByText('Сейчас 4 из 10')).toBeInTheDocument();
    expect(within(badges).getAllByText('· видят заказчики')).toHaveLength(2);

    const complete = screen.getByRole('region', { name: /^Профиль заполнен на \d+%$/ });
    expect(within(complete).getByRole('link', { name: 'Фото профиля' })).toHaveAttribute('href', '/blogger');
    expect(within(complete).getByRole('link', { name: 'Свободные даты' })).toHaveAttribute('href', '/blogger/calendar');
  });

  it('в прайсе — цены у похожих блогеров под полем цены', async () => {
    mockOwnProfile(BLOGGER_ID, { channels: [telegram] });
    mockSignedIn('blogger@example.com');
    await startSession();
    renderApp('/blogger/channels');

    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Изменить цены' }));
    expect(await screen.findByText(/У похожих блогеров обычно 800\sтыс\.\sсум – 1,5\sмлн\sсум \(12 блогеров, 24 тыс\.–96 тыс\. подписчиков\)/)).toBeInTheDocument();
  });

  it('анкета: языки и блоки «О себе» уходят на сервер; работы добавляются, меняются и удаляются', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID, { channels: [telegram] });
    mockSignedIn('blogger@example.com');
    await startSession();
    renderApp('/blogger');

    await user.click(await screen.findByRole('checkbox', { name: 'Узбекский' }));
    await user.type(screen.getByLabelText('С кем работал'), 'Evos');
    await user.click(screen.getByRole('button', { name: 'Сохранить анкету' }));
    expect(await screen.findByText('Анкета сохранена.')).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Узбекский' })).toBeChecked();

    const works = screen.getByRole('region', { name: 'Лучшие работы' });
    expect(within(works).getByText('Работ пока нет')).toBeInTheDocument();
    await user.type(within(works).getByLabelText('Ссылка на пост или видео'), 'https://example.com/post');
    await user.type(within(works).getByLabelText('Комментарий'), 'Рилс для кофейни');
    await user.click(within(works).getByRole('button', { name: 'Добавить работу' }));
    expect(await within(works).findByText(/Нужна ссылка https на пост/)).toBeInTheDocument();

    await user.clear(within(works).getByLabelText('Ссылка на пост или видео'));
    await user.type(within(works).getByLabelText('Ссылка на пост или видео'), 'https://www.instagram.com/reel/C1abc/');
    await user.click(within(works).getByRole('button', { name: 'Добавить работу' }));
    expect(await within(works).findByText('Рилс для кофейни')).toBeInTheDocument();

    await user.click(within(works).getByRole('button', { name: 'Изменить' }));
    const caption = within(works).getAllByLabelText('Комментарий')[0] as HTMLElement;
    await user.clear(caption);
    await user.type(caption, 'Рилс для Kofe Lab');
    await user.click(within(works).getByRole('button', { name: 'Сохранить' }));
    expect(await within(works).findByText('Рилс для Kofe Lab')).toBeInTheDocument();

    await user.click(within(works).getByRole('button', { name: 'Удалить работу: Рилс для Kofe Lab' }));
    expect(await within(works).findByText('Работ пока нет')).toBeInTheDocument();
  });
});

