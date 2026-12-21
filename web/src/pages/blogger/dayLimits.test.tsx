import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockOwnProfile } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { addDays } from '@/features/profile/calendar';
import { startSession } from '@/shared/auth';
import { parseDateOnly, todayInTashkent } from '@/shared/lib/date';
import { renderApp } from '@/test/renderApp';

const BLOGGER_ID = '0190f7a4-0000-7000-8000-000000000001';
const dayLabel = new Intl.DateTimeFormat('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' });

const telegram = {
  id: '0190f7a4-3333-7000-8000-0000000000c1',
  platform: 'telegram' as const,
  handle: 'aziz_tech',
  url: 'https://t.me/aziz_tech',
  adsAllowed: true,
  stats: { subscribers: 48000, averageViews: 12000, statsPeriodDays: 30, statsPostsCount: 20, statsUpdatedAt: new Date().toISOString(), statsLevel: 'declared' as const },
  ownership: { status: 'unverified' as const, code: 'PB-AAAAAA', requestedAt: null, rejectReason: null },
  prices: [
    { format: 'post' as const, price: { amount: '100000000', currency: 'UZS' }, pinHours: 24, keepDays: 7, note: null, dailyLimit: 2 },
  ],
};

describe('реклам в день по дням', () => {
  afterEach(() => server.events.removeAllListeners());

  it('на выбранный день — 1 пост вместо 2 из прайса; день подписан в календаре, сброс — «как в прайсе»', async () => {
    const user = userEvent.setup();
    const sent: unknown[] = [];
    server.events.on('request:start', async ({ request }) => {
      if (request.url.endsWith('/api/blogger/day-limits')) sent.push(await request.clone().json());
    });
    mockOwnProfile(BLOGGER_ID, { version: 3, channels: [telegram] });
    mockSignedIn('blogger@example.com');
    await startSession();
    renderApp('/blogger/calendar');

    await screen.findByRole('heading', { name: 'Сколько реклам в выбранные дни' });
    expect(screen.getByText('Особых дней нет: каждый свободный день — 2 в день.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Выберите дни в календаре' })).toBeDisabled();

    const day = addDays(todayInTashkent(), 2);
    const name = dayLabel.format(parseDateOnly(day));
    await user.click(screen.getByRole('button', { name: `${name}, занято` }));
    await user.selectOptions(screen.getByLabelText('@aziz_tech · Пост в канале: реклам в день'), '1');
    await user.click(screen.getByRole('button', { name: 'Применить к 1 дню' }));

    expect(await screen.findByText(/1 день — по 1 в день/)).toBeInTheDocument();
    expect(sent[0]).toEqual({ channelId: telegram.id, format: 'post', days: [day], dailyLimit: 1, version: 3 });
    expect(screen.getByRole('button', { name: `${name}, занято, реклам в этот день: 1` })).toBeInTheDocument();
    expect(screen.getByText(/^Особые дни: .+ — 1\./)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: `${name}, занято, реклам в этот день: 1` }));
    await user.click(screen.getByRole('button', { name: 'Применить к 1 дню' }));
    expect(await screen.findByText(/как в прайсе \(2\) в день/)).toBeInTheDocument();
    expect(sent[1]).toMatchObject({ days: [day], dailyLimit: null });
    expect(screen.getByRole('button', { name: `${name}, занято` })).toBeInTheDocument();
  });
});
