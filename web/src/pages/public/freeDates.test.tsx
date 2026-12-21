import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockOwnProfile } from '@/mocks/profiles';
import { addDays } from '@/features/profile/calendar';
import { parseDateOnly, todayInTashkent } from '@/shared/lib/date';
import { renderApp } from '@/test/renderApp';

const dayLabel = new Intl.DateTimeFormat('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' });
const monthLabel = new Intl.DateTimeFormat('ru-RU', { month: 'long', year: 'numeric' });

function bloggerFreeFromToday() {
  const today = todayInTashkent();
  return mockOwnProfile('0190f7a4-0000-7000-8000-0000000000f1', {
    id: '0190f7a4-3333-7000-8000-0000000000f1',
    availability: [{ from: today, to: addDays(today, 120) }],
    channels: [
      {
        id: '0190f7a4-3333-7000-8000-0000000000f2',
        platform: 'telegram',
        handle: 'free_today',
        url: 'https://t.me/free_today',
        adsAllowed: true,
        stats: { subscribers: 10000, averageViews: 3000, statsPeriodDays: 30, statsPostsCount: 20, statsUpdatedAt: new Date().toISOString(), statsLevel: 'declared' },
        ownership: { status: 'verified', code: 'PB-BBBBBB', requestedAt: null, rejectReason: null },
        prices: [{ format: 'post', price: { amount: '50000000', currency: 'UZS' }, pinHours: null, keepDays: null, note: null, dailyLimit: 2 }],
      },
    ],
  });
}

describe('свободные даты в профиле блогера', () => {
  it('свободный сегодня день можно заказать: в календаре он свободен, время выхода — в переписке', async () => {
    const profile = bloggerFreeFromToday();
    renderApp(`/bloggers/${profile.id}?tab=prices`);

    const calendar = await screen.findByRole('group', { name: 'Свободные даты блогера' });
    const today = todayInTashkent();
    expect(within(calendar).getByRole('button', { name: `${dayLabel.format(parseDateOnly(today))}, свободно` })).toBeInTheDocument();
    expect(screen.getByText(/^Свободен сегодня\. Время выхода рекламы обговорите с блогером/)).toBeInTheDocument();
  });

  it('«Развернуть» и щелчок по дню открывают большой календарь на тех же месяцах, нажатый день подсвечен', async () => {
    const user = userEvent.setup();
    const profile = bloggerFreeFromToday();
    renderApp(`/bloggers/${profile.id}?tab=prices`);

    const calendar = await screen.findByRole('group', { name: 'Свободные даты блогера' });
    await user.click(within(calendar).getByRole('button', { name: 'Следующий месяц' }));
    await user.click(within(calendar).getByRole('button', { name: 'Следующий месяц' }));
    const shown = parseDateOnly(todayInTashkent());
    const third = monthLabel.format(new Date(shown.getFullYear(), shown.getMonth() + 2, 1));
    expect(within(calendar).getByRole('region', { name: third })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Развернуть: места по дням' }));
    let big = await screen.findByRole('dialog', { name: 'Свободные места по дням' });
    expect(within(big).getByRole('region', { name: third })).toBeInTheDocument();
    await user.click(within(big).getByRole('button', { name: 'Закрыть' }));

    const day = within(within(calendar).getByRole('region', { name: third })).getAllByRole('button', { name: /, свободно$/ })[3] as HTMLElement;
    await user.click(day);
    big = await screen.findByRole('dialog', { name: 'Свободные места по дням' });
    const month = within(big).getByRole('region', { name: third });
    expect(month.querySelector('.is-selected')).not.toBeNull();
  });
});
