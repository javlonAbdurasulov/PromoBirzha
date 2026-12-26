import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { mockOwnProfile } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { addDays } from '@/features/profile/calendar';
import { todayInTashkent } from '@/shared/lib/date';
import { startSession } from '@/shared/auth';
import { parseDateOnly } from '@/shared/lib/date';
import type { OwnChannel } from '@/shared/api/types';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('./BloggerCabinetPage'));

const BLOGGER_ID = '0190f7a4-0000-7000-8000-000000000001';
const dayLabel = new Intl.DateTimeFormat('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' });
const TG_ID = '0190f7a4-5555-7000-8000-000000000001';
const IG_ID = '0190f7a4-5555-7000-8000-000000000002';

/** Площадка в кабинете: свободные даты теперь у каждой площадки свои (ADR 0033). */
function ownChannel(id: string, platform: OwnChannel['platform'], handle: string, availability: OwnChannel['availability'] = []): OwnChannel {
  return {
    id,
    platform,
    handle,
    url: platform === 'telegram' ? `https://t.me/${handle}` : `https://instagram.com/${handle}`,
    adsAllowed: true,
    stats: { subscribers: 15000, averageViews: 4200, statsPeriodDays: 30, statsPostsCount: 20, statsUpdatedAt: new Date().toISOString(), statsLevel: 'declared' },
    ownership: { status: 'verified', code: 'PB-AAAA11', requestedAt: null, rejectReason: null },
    prices: [{ format: 'post', price: { amount: '50000000', currency: 'UZS' }, pinHours: null, keepDays: null, note: null, dailyLimit: 1 }],
    latestStatsReview: null,
    availability,
  };
}

async function openCabinet(path = '/blogger/channels') {
  mockSignedIn('blogger@example.com');
  await startSession();
  return renderApp(path);
}

async function addTelegram(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getAllByRole('button', { name: 'Добавить площадку' })[0] as HTMLElement);
  const dialog = await screen.findByRole('dialog', { name: 'Новая площадка' });
  await user.type(within(dialog).getByLabelText('Аккаунт'), 'https://t.me/Aziz_Tech');
  await user.type(within(dialog).getByLabelText('Подписчики'), '15000');
  await user.type(within(dialog).getByLabelText('Просмотры'), '4200');
  await user.type(within(dialog).getByLabelText('По скольким публикациям'), '20');
  await user.click(within(dialog).getByRole('button', { name: 'Добавить' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
}

describe('кабинет блогера', () => {
  it('без профиля — анкета; после создания появляются площадки и даты', async () => {
    const user = userEvent.setup();
    await openCabinet('/blogger');

    await screen.findByRole('heading', { name: 'Профиль блогера' });
    expect(screen.queryByRole('heading', { name: 'Фото, галерея и видео' })).not.toBeInTheDocument();

    await user.type(screen.getByLabelText('Имя или название блога'), 'Азиз Рахимов');
    await user.type(screen.getByLabelText('Заголовок профиля'), 'Обзоры гаджетов');
    // Без тематики профиль не создаётся: по ней блогера находят в поиске.
    await user.click(screen.getByRole('button', { name: 'Создать профиль' }));
    expect(await screen.findByText('Выберите хотя бы одну тематику — без неё вас не найдут в поиске.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Технологии' }));
    await user.click(screen.getByRole('button', { name: 'Игры' }));
    await user.click(screen.getByRole('button', { name: 'Образование' }));
    expect(screen.getByRole('button', { name: 'Технологии' })).toHaveAttribute('aria-pressed', 'true');
    // Три выбраны — остальные недоступны, пока одну не снимут.
    expect(screen.getByRole('button', { name: 'Авто' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Образование' }));
    expect(screen.getByRole('button', { name: 'Авто' })).toBeEnabled();
    await user.click(screen.getByRole('button', { name: 'Создать профиль' }));

    expect(await screen.findByRole('heading', { name: 'Азиз Рахимов' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Фото, галерея и видео' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Как видят заказчики' })).toBeInTheDocument();

    // Площадки и даты — свои разделы кабинета слева.
    const nav = screen.getByRole('navigation', { name: 'Разделы кабинета' });
    await user.click(within(nav).getByRole('link', { name: 'Площадки и цены' }));
    expect(await screen.findByText('Пока нет ни одной площадки')).toBeInTheDocument();
  });

  it('площадка: имя из ссылки, охват «со слов блогера», код → на проверку', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });

    await addTelegram(user);

    const channels = await screen.findByRole('list', { name: 'Площадки' });
    const row = (await within(channels).findByRole('link', { name: /@aziz_tech/ })).closest('li') as HTMLElement;
    expect(within(row).getByText('≈ 4,2 тыс. просмотров')).toBeInTheDocument();
    expect(within(row).getByText('со слов блогера')).toBeInTheDocument();
    expect(within(row).getByText('в среднем на публикацию за 30 дней, по 20 публикациям')).toBeInTheDocument();
    expect(within(row).getByText(/^PB-/)).toBeInTheDocument();

    await user.click(within(row).getByRole('button', { name: 'Код в описании — проверить' }));
    expect(await within(row).findByText(/Ждёт проверки модератора/)).toBeInTheDocument();

    // Площадка одна — она и есть основной аккаунт: в шапке блогер виден под ней.
    expect(screen.getByRole('button', { name: 'Аккаунт: @aziz_tech' })).toBeInTheDocument();
  });

  it('цифрам больше месяца — просьба обновить; «Цифры прежние» сдвигает только дату', async () => {
    const user = userEvent.setup();
    const old = new Date(Date.now() - 40 * 24 * 60 * 60 * 1000).toISOString();
    mockOwnProfile(BLOGGER_ID, {
      channels: [
        {
          id: '0190f7a4-3333-7000-8000-0000000000c1',
          platform: 'telegram',
          handle: 'aziz_tech',
          url: 'https://t.me/aziz_tech',
          adsAllowed: true,
          stats: { subscribers: 15000, averageViews: null, statsPeriodDays: null, statsPostsCount: null, statsUpdatedAt: old, statsLevel: 'declared' },
          ownership: { status: 'verified', code: 'PB-AAAAAA', requestedAt: null, rejectReason: null },
          prices: [],
        },
      ],
    });
    await openCabinet();

    const notice = await screen.findByText(/Цифрам больше 30 дней/);
    const row = notice.closest('li') as HTMLElement;
    expect(within(row).getByRole('button', { name: 'Обновить цифры' })).toBeInTheDocument();

    await user.click(within(row).getByRole('button', { name: 'Цифры прежние' }));

    await waitFor(() => expect(screen.queryByText(/Цифрам больше 30 дней/)).not.toBeInTheDocument());
    expect(within(row).getByText(/^Цифры на /)).toBeInTheDocument();
    expect(within(row).getByText('15 тыс. подписчиков')).toBeInTheDocument();
  });

  it('адрес площадки: имя без @ понимается сразу, ошибка объясняет что не так', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });
    await user.click(screen.getAllByRole('button', { name: 'Добавить площадку' })[0] as HTMLElement);
    const dialog = await screen.findByRole('dialog', { name: 'Новая площадка' });
    const field = within(dialog).getByLabelText('Аккаунт');

    // Телефон не исправляет имя: без заглавной буквы и автозамены.
    expect(field).toHaveAttribute('autocapitalize', 'none');
    expect(field).toHaveAttribute('autocorrect', 'off');

    await user.type(field, 'Aziz Tech');
    await user.type(within(dialog).getByLabelText('Подписчики'), '15000');
    await user.click(within(dialog).getByRole('button', { name: 'Добавить' }));
    expect(await within(dialog).findByText(/не бывает пробелов/)).toBeInTheDocument();

    await user.clear(field);
    await user.type(field, 'Aziz_Tech');
    expect(within(dialog).getByText('Будет: @aziz_tech')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Добавить' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });

  it('цены без галочек: вписал цену — формат продаётся; закреп и «реклам в день» рядом', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.method === 'PUT' && request.url.endsWith('/prices')) sent = await request.clone().json();
    });
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });
    await addTelegram(user);

    await user.click(await screen.findByRole('button', { name: 'Указать цены' }));
    // У Telegram один формат — сразу поле цены, без выбора формата.
    expect(screen.queryByRole('group', { name: 'Сторис' })).not.toBeInTheDocument();
    const post = screen.getByRole('group', { name: 'Пост в канале' });
    expect(within(post).queryByRole('checkbox')).not.toBeInTheDocument();
    expect(within(post).getByLabelText('Цена, сум')).toHaveAttribute('placeholder', 'Не продаю');
    expect(within(post).queryByLabelText('Реклам в день')).not.toBeInTheDocument();

    await user.type(within(post).getByLabelText('Цена, сум'), '1200000');
    expect(within(post).getByLabelText('Цена, сум')).toHaveValue('1 200 000');
    expect(screen.getByText('Не забудьте сохранить')).toBeInTheDocument();

    expect(within(post).getByLabelText('Реклам в день')).toHaveValue('1');
    expect(within(post).getByRole('button', { name: /^Меньше реклам в день/ })).toBeDisabled();
    await user.click(within(post).getByRole('button', { name: /^Больше реклам в день/ }));
    expect(within(post).getByLabelText('Реклам в день')).toHaveValue('2');

    await user.click(within(post).getByRole('button', { name: /^Закреп и срок/ }));
    expect(within(post).getByLabelText('Закреп, часов')).toHaveFocus();
    await user.type(within(post).getByLabelText('Закреп, часов'), '24');
    await user.click(screen.getByRole('button', { name: 'Сохранить цены' }));

    expect(await screen.findByRole('button', { name: 'Изменить цены' })).toBeInTheDocument();
    expect(sent).toEqual({
      prices: [{ format: 'post', price: { amount: '120000000', currency: 'UZS' }, pinHours: 24, keepDays: null, note: null, cash: null, dailyLimit: 2 }],
    });
    server.events.removeAllListeners();
  });

  it('у Instagram все форматы сразу: уходят только те, где вписана цена', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.method === 'PUT' && request.url.endsWith('/prices')) sent = await request.clone().json();
    });
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });

    await user.click(screen.getAllByRole('button', { name: 'Добавить площадку' })[0] as HTMLElement);
    const dialog = await screen.findByRole('dialog', { name: 'Новая площадка' });
    await user.selectOptions(within(dialog).getByLabelText('Площадка'), 'instagram');
    await user.type(within(dialog).getByLabelText('Аккаунт'), 'aziz.reviews');
    await user.type(within(dialog).getByLabelText('Подписчики'), '9000');
    await user.type(within(dialog).getByLabelText('Просмотры'), '2100');
    await user.type(within(dialog).getByLabelText('По скольким публикациям'), '12');
    await user.click(within(dialog).getByRole('button', { name: 'Добавить' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    await user.click(await screen.findByRole('button', { name: 'Указать цены' }));
    const reels = screen.getByRole('group', { name: 'Reels' });
    const story = screen.getByRole('group', { name: 'Сторис' });
    expect(screen.getByRole('group', { name: 'Пост в ленте' })).toBeInTheDocument();
    expect(screen.getByText('Впишите цену у форматов, которые продаёте. Пустое поле — формат не продаётся.', { exact: false })).toBeInTheDocument();

    await user.type(within(reels).getByLabelText('Цена, сум'), '900000');
    // У сторис закрепа и срока нет — только наличная часть.
    await user.type(within(story).getByLabelText('Цена, сум'), '300000');
    expect(within(story).queryByRole('button', { name: /^Закреп и срок/ })).not.toBeInTheDocument();
    expect(within(story).getByRole('button', { name: /^Часть цены наличными/ })).toBeInTheDocument();
    // Передумал продавать сторис — стёр цену.
    await user.clear(within(story).getByLabelText('Цена, сум'));
    expect(within(story).queryByLabelText('Реклам в день')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Сохранить цены' }));
    expect(await screen.findByRole('button', { name: 'Изменить цены' })).toBeInTheDocument();
    expect(sent).toEqual({
      prices: [{ format: 'video', price: { amount: '90000000', currency: 'UZS' }, pinHours: null, keepDays: null, note: null, cash: null, dailyLimit: 1 }],
    });
    server.events.removeAllListeners();
  });

  it('часть цены — наличными: полная цена и наличная часть уходят вместе, наличные меньше цены', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.method === 'PUT' && request.url.endsWith('/prices')) sent = await request.clone().json();
    });
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });
    await addTelegram(user);

    await user.click(await screen.findByRole('button', { name: 'Указать цены' }));
    await user.type(screen.getByLabelText('Цена, сум'), '10000000');
    await user.click(screen.getByRole('button', { name: /^Часть цены наличными/ }));
    expect(screen.getByLabelText('Из цены наличными, сум')).toHaveFocus();

    await user.type(screen.getByLabelText('Из цены наличными, сум'), '10000000');
    expect(screen.getByText('Наличными — меньше полной цены')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Сохранить цены' }));
    expect(await screen.findByText('Целое число сумов, меньше полной цены')).toBeInTheDocument();
    expect(sent).toBeNull();

    await user.clear(screen.getByLabelText('Из цены наличными, сум'));
    await user.type(screen.getByLabelText('Из цены наличными, сум'), '4000000');
    expect(screen.getByText(/Через сайт: 6 000 000 сум — под защитой платформы/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Сохранить цены' }));

    expect(await screen.findByRole('button', { name: 'Изменить цены' })).toBeInTheDocument();
    expect(screen.getByText(/из цены 4\sмлн\sсум наличными/)).toBeInTheDocument();
    expect(sent).toEqual({
      prices: [
        {
          format: 'post',
          price: { amount: '1000000000', currency: 'UZS' },
          pinHours: null,
          keepDays: null,
          note: null,
          cash: { amount: '400000000', currency: 'UZS' },
          dailyLimit: 1,
        },
      ],
    });
    server.events.removeAllListeners();
  });

  it('наличную часть можно убрать: тогда через сайт идёт вся цена', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.method === 'PUT' && request.url.endsWith('/prices')) sent = await request.clone().json();
    });
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });
    await addTelegram(user);

    await user.click(await screen.findByRole('button', { name: 'Указать цены' }));
    await user.type(screen.getByLabelText('Цена, сум'), '500000');
    await user.click(screen.getByRole('button', { name: /^Часть цены наличными/ }));
    await user.type(screen.getByLabelText('Из цены наличными, сум'), '100000');
    await user.click(screen.getByRole('button', { name: /^Убрать наличную часть/ }));
    expect(screen.queryByLabelText('Из цены наличными, сум')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Сохранить цены' }));

    expect(await screen.findByRole('button', { name: 'Изменить цены' })).toBeInTheDocument();
    expect(sent).toEqual({
      prices: [{ format: 'post', price: { amount: '50000000', currency: 'UZS' }, pinHours: null, keepDays: null, note: null, cash: null, dailyLimit: 1 }],
    });
    server.events.removeAllListeners();
  });

  it('календарь: выбранные дни становятся свободными и сохраняются периодом с версией профиля', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.url.endsWith('/api/blogger/availability')) sent = await request.clone().json();
    });
    mockOwnProfile(BLOGGER_ID, { version: 4, channels: [ownChannel(TG_ID, 'telegram', 'aziz_tech')] });
    await openCabinet('/blogger/calendar');
    await screen.findByRole('heading', { name: 'Свободные даты' });

    const today = todayInTashkent();
    const tomorrow = addDays(today, 1);
    const dayName = (day: string) => dayLabel.format(parseDateOnly(day));
    const day = screen.getByRole('button', { name: `${dayName(tomorrow)}, занято` });
    expect(day).toHaveAttribute('aria-pressed', 'false');
    await user.click(day);
    expect(day).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByText('Выбрано: 1 день')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Сделать свободными' }));
    expect(screen.getByRole('button', { name: `${dayName(tomorrow)}, свободно` })).toHaveAttribute('aria-pressed', 'false');

    await user.click(screen.getByRole('button', { name: 'Сохранить даты' }));
    expect(await screen.findByText('Свободные даты сохранены.')).toBeInTheDocument();
    expect(sent).toEqual({ ranges: [{ from: tomorrow, to: tomorrow }], version: 4, channelIds: [TG_ID] });
    server.events.removeAllListeners();
  });

  it('календарь: «свободны все, кроме выбранных» — на год вперёд без выбранного дня', async () => {
    const user = userEvent.setup();
    let sent: unknown = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.url.endsWith('/api/blogger/availability')) sent = await request.clone().json();
    });
    mockOwnProfile(BLOGGER_ID, { version: 4, channels: [ownChannel(TG_ID, 'telegram', 'aziz_tech')] });
    await openCabinet('/blogger/calendar');
    await screen.findByRole('heading', { name: 'Свободные даты' });

    const today = todayInTashkent();
    const day = addDays(today, 2);
    await user.click(screen.getByRole('button', { name: new RegExp(`^${dayLabel.format(parseDateOnly(day))},`) }));
    await user.click(screen.getByRole('button', { name: 'Свободны все, кроме выбранных' }));
    await user.click(screen.getByRole('button', { name: 'Сохранить даты' }));

    expect(await screen.findByText('Свободные даты сохранены.')).toBeInTheDocument();
    expect(sent).toEqual({
      ranges: [
        { from: today, to: addDays(today, 1) },
        { from: addDays(today, 3), to: addDays(today, 365) },
      ],
      version: 4,
      channelIds: [TG_ID],
    });
    server.events.removeAllListeners();
  });

  it('календарь: «заняты все, кроме выбранных» оставляет свободным только выбранное, Shift — диапазон', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID, { version: 4, channels: [ownChannel(TG_ID, 'telegram', 'aziz_tech')] });
    await openCabinet('/blogger/calendar');
    await screen.findByRole('heading', { name: 'Свободные даты' });

    const today = todayInTashkent();
    const name = (offset: number) => new RegExp(`^${dayLabel.format(parseDateOnly(addDays(today, offset)))},`);
    await user.click(screen.getByRole('button', { name: name(1) }));
    await user.keyboard('{Shift>}');
    await user.click(screen.getByRole('button', { name: name(3) }));
    await user.keyboard('{/Shift}');
    expect(screen.getByText('Выбрано: 3 дня')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Заняты все, кроме выбранных' }));
    expect(screen.getByText(/^Telegram @aziz_tech: свободно 3 дня, ближайший —/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: name(4) })).toHaveAccessibleName(/, занято$/);
  });

  it('календарь по площадкам: даты Telegram копируются в Instagram и применяются ко всем одним запросом', async () => {
    const user = userEvent.setup();
    const sent: unknown[] = [];
    server.events.on('request:start', async ({ request }) => {
      if (request.url.endsWith('/api/blogger/availability')) sent.push(await request.clone().json());
    });
    const today = todayInTashkent();
    const name = (offset: number) => new RegExp(`^${dayLabel.format(parseDateOnly(addDays(today, offset)))},`);
    mockOwnProfile(BLOGGER_ID, {
      version: 4,
      channels: [
        ownChannel(TG_ID, 'telegram', 'aziz_tech', [{ from: addDays(today, 1), to: addDays(today, 2) }]),
        ownChannel(IG_ID, 'instagram', 'aziz.tech'),
      ],
    });
    await openCabinet('/blogger/calendar');
    await screen.findByRole('heading', { name: 'Свободные даты' });

    const channels = screen.getByRole('group', { name: 'Чьи даты показать' });
    expect(within(channels).getByRole('button', { name: /Telegram @aziz_tech.*свободно 2 дня/ })).toHaveAttribute('aria-pressed', 'true');
    await user.click(within(channels).getByRole('button', { name: /Instagram @aziz\.tech.*нет свободных дней/ }));
    expect(screen.getByRole('button', { name: name(1) })).toHaveAccessibleName(/, занято$/);

    // «Сделать как в Telegram»: даты Telegram переносятся в Instagram, пока только в черновик.
    await user.click(screen.getByRole('button', { name: 'Сделать как в Telegram @aziz_tech' }));
    expect(screen.getByRole('button', { name: name(1) })).toHaveAccessibleName(/, свободно$/);
    expect(within(channels).getByRole('button', { name: /Instagram @aziz\.tech.*не сохранено/ })).toBeInTheDocument();

    // Ещё день в Instagram — и эти даты всем площадкам: одинаковые даты уходят одним запросом.
    await user.click(screen.getByRole('button', { name: name(5) }));
    await user.click(screen.getByRole('button', { name: 'Сделать свободными' }));
    await user.click(screen.getByRole('button', { name: 'Даты Instagram @aziz.tech — всем площадкам' }));
    await user.click(screen.getByRole('button', { name: 'Сохранить даты (2 площадки)' }));

    expect(await screen.findByText('Свободные даты сохранены: 2 площадки.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        ranges: [
          { from: addDays(today, 1), to: addDays(today, 2) },
          { from: addDays(today, 5), to: addDays(today, 5) },
        ],
        version: 4,
        channelIds: [TG_ID, IG_ID],
      },
    ]);
    server.events.removeAllListeners();
  });

  it('у площадки без цены даты отметить нельзя: видно почему, и «всем площадкам» её пропускает', async () => {
    const user = userEvent.setup();
    const today = todayInTashkent();
    const free = [{ from: addDays(today, 1), to: addDays(today, 2) }];
    mockOwnProfile(BLOGGER_ID, {
      version: 4,
      primaryChannelId: IG_ID,
      channels: [{ ...ownChannel(IG_ID, 'instagram', 'aziz.tech'), prices: [] }, ownChannel(TG_ID, 'telegram', 'aziz_tech', free)],
    });
    await openCabinet('/blogger/calendar');
    await screen.findByRole('heading', { name: 'Свободные даты' });

    // Основная площадка без цены — открываемся на той, где даты можно отмечать.
    const channels = screen.getByRole('group', { name: 'Чьи даты показать' });
    expect(within(channels).getByRole('button', { name: /Telegram @aziz_tech/ })).toHaveAttribute('aria-pressed', 'true');
    await user.click(screen.getByRole('button', { name: 'Даты Telegram @aziz_tech — всем площадкам' }));
    expect(await screen.findByText(/Без цен пропущены: Instagram @aziz\.tech/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Сохранить даты' })).toBeDisabled();

    await user.click(within(channels).getByRole('button', { name: /Instagram @aziz\.tech.*цена не указана/ }));
    expect(screen.getByRole('heading', { name: 'Сначала укажите цену для Instagram @aziz.tech' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Сделать свободными' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Указать цену' })).toHaveAttribute('href', '/blogger/channels');
  });

  it('календарь без площадок объясняет, что даты — у каждой площадки', async () => {
    mockOwnProfile(BLOGGER_ID);
    await openCabinet('/blogger/calendar');
    expect(await screen.findByText(/Свободные даты задаются для каждой площадки отдельно/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'К площадкам' })).toHaveAttribute('href', '/blogger/channels');
  });

  it('правка из другой вкладки: 409 и кнопка загрузить свежую версию', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID, { version: 4, channels: [ownChannel(TG_ID, 'telegram', 'aziz_tech')] });
    await openCabinet('/blogger/calendar');
    await screen.findByRole('heading', { name: 'Свободные даты' });
    mockOwnProfile(BLOGGER_ID, { version: 9, channels: [ownChannel(TG_ID, 'telegram', 'aziz_tech')] });

    await user.click(screen.getAllByRole('button', { name: /, занято$/ }).find((b) => !(b as HTMLButtonElement).disabled) as HTMLElement);
    await user.click(screen.getByRole('button', { name: 'Сделать свободными' }));
    await user.click(screen.getByRole('button', { name: 'Сохранить даты' }));

    expect(await screen.findByText('Профиль изменился в другой вкладке.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Загрузить свежую версию' })).toBeInTheDocument();
  });

  it('удаление площадки — после подтверждения', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });
    await addTelegram(user);

    await user.click(await screen.findByRole('button', { name: 'Удалить Telegram @aziz_tech' }));
    const dialog = await screen.findByRole('dialog', { name: 'Удалить площадку?' });
    await user.click(within(dialog).getByRole('button', { name: 'Удалить' }));

    expect(await screen.findByText('Пока нет ни одной площадки')).toBeInTheDocument();
  });

  it('ошибка сервера при добавлении площадки — у поля', async () => {
    const user = userEvent.setup();
    server.use(
      http.post('/api/blogger/channels', () =>
        HttpResponse.json(
          { status: 400, title: 'Проверьте поля формы.', code: 'validation.failed', errors: { handle: ['Этот аккаунт уже добавлен.'] } },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });

    await user.click(screen.getAllByRole('button', { name: 'Добавить площадку' })[0] as HTMLElement);
    const dialog = await screen.findByRole('dialog', { name: 'Новая площадка' });
    await user.type(within(dialog).getByLabelText('Аккаунт'), 'aziz_tech');
    await user.type(within(dialog).getByLabelText('Подписчики'), '100');
    await user.click(within(dialog).getByRole('button', { name: 'Добавить' }));

    await waitFor(() => expect(within(dialog).getByLabelText('Аккаунт')).toHaveAccessibleDescription(/Этот аккаунт уже добавлен/));
  });
});

describe('основной аккаунт', () => {
  it('блогер с двумя площадками выбирает, под каким аккаунтом его видят', async () => {
    const user = userEvent.setup();
    mockOwnProfile(BLOGGER_ID);
    await openCabinet();
    await screen.findByRole('heading', { name: 'Площадки и цены' });
    await addTelegram(user);
    expect(screen.queryByRole('heading', { name: 'Основной аккаунт' })).not.toBeInTheDocument();

    await user.click(screen.getAllByRole('button', { name: 'Добавить площадку' })[0] as HTMLElement);
    const dialog = await screen.findByRole('dialog', { name: 'Новая площадка' });
    await user.selectOptions(within(dialog).getByLabelText('Площадка'), 'instagram');
    await user.type(within(dialog).getByLabelText('Аккаунт'), 'aziz.reviews');
    await user.type(within(dialog).getByLabelText('Подписчики'), '9000');
    await user.type(within(dialog).getByLabelText('Просмотры'), '2100');
    await user.type(within(dialog).getByLabelText('По скольким публикациям'), '12');
    await user.click(within(dialog).getByRole('button', { name: 'Добавить' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    const main = await screen.findByRole('group', { name: 'Основной аккаунт' });
    expect(within(main).getByRole('radio', { name: /@aziz_tech/ })).toBeChecked();
    // Не выбирал — видно, что выбор сделан за него, и его можно оставить одной кнопкой.
    expect(screen.getByText(/пока основным считается @aziz_tech/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Оставить @aziz_tech' })).toBeInTheDocument();

    // В профиле — напоминание выбрать.
    const nav = screen.getByRole('navigation', { name: 'Разделы кабинета' });
    await user.click(within(nav).getByRole('link', { name: 'Профиль' }));
    const hint = await screen.findByRole('complementary', { name: 'Выберите, какой аккаунт видят компании' });
    await user.click(within(hint).getByRole('link', { name: 'Выбрать аккаунт' }));

    const again = await screen.findByRole('group', { name: 'Основной аккаунт' });
    await user.click(within(again).getByRole('radio', { name: /@aziz\.reviews/ }));

    expect(await screen.findByText('Основной аккаунт выбран.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Аккаунт: @aziz.reviews' })).toBeInTheDocument());
    expect(screen.queryByRole('button', { name: /^Оставить/ })).not.toBeInTheDocument();

    await user.click(within(nav).getByRole('link', { name: 'Профиль' }));
    await screen.findByRole('heading', { level: 1 });
    expect(screen.queryByRole('complementary', { name: /Выберите, какой аккаунт/ })).not.toBeInTheDocument();
  });
});
