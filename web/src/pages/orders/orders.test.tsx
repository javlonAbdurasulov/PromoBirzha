import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_COMPANY_ID, mockBalance, mockOrder } from '@/mocks/payments';
import { DEMO_BLOGGER_ID } from '@/mocks/profiles';
import { startSession } from '@/shared/auth';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('@/pages/public/BloggerPublicPage'));

const today = () => {
  const now = new Date(Date.now() + 5 * 3_600_000);
  return now.toISOString().slice(0, 10);
};

async function signIn(email: string) {
  mockSignedIn(email);
  await startSession();
}

describe('заказы', () => {
  it('компания отправляет заявку: день, тематика, задача — деньги не списываются', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    await signIn('company@example.com');
    const { router } = renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices`);

    await user.click(await screen.findByRole('button', { name: 'Заказать: Пост в канале, закреп 24 ч, не удалять 7 дней' }));
    const dialog = await screen.findByRole('dialog', { name: 'Заявка на размещение' });
    expect(within(dialog).getByText(/Сейчас деньги не списываются/)).toBeInTheDocument();
    expect(within(dialog).getByText(/пометкой «Реклама» и названием вашей компании/)).toBeInTheDocument();

    await user.click(within(dialog).getByRole('button', { name: 'Отправить заявку' }));
    expect(within(dialog).getByText('Выберите день выхода.')).toBeInTheDocument();
    expect(within(dialog).getByText('Коротко напишите, что рекламируете.')).toBeInTheDocument();

    const select = within(dialog).getByLabelText('День выхода');
    const firstDay = within(select).getAllByRole('option')[1] as HTMLOptionElement;
    await user.selectOptions(select, firstDay.value);
    await user.type(within(dialog).getByLabelText('Что рекламируете'), 'Кофейня, новое меню');
    await user.type(within(dialog).getByLabelText('Задача блогеру'), 'Расскажите о новом меню и дайте ссылку на сайт.');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить заявку' }));

    expect(await screen.findByText('Заявка у блогера', { selector: 'h2' })).toBeInTheDocument();
    expect(router.state.location.pathname).toMatch(/^\/orders\//);
    expect(screen.getByText(/Деньги пока не списаны/)).toBeInTheDocument();
    expect(screen.getByText('Кофейня, новое меню')).toBeInTheDocument();
  });

  it('часть цены наличными: в заявке видно, сколько через сайт и сколько наличными', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    await signIn('company@example.com');
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices`);

    await user.click(await screen.findByRole('button', { name: /^Заказать: Reels, .*из цены 1\sмлн\sсум наличными/ }));
    const dialog = await screen.findByRole('dialog', { name: 'Заявка на размещение' });
    expect(within(dialog).getByText(/платформа эту часть не гарантирует/)).toBeInTheDocument();
    expect(within(dialog).getByText(/1\s500\s000\sсум заморозятся/)).toBeInTheDocument();

    const select = within(dialog).getByLabelText('День выхода');
    await user.selectOptions(select, (within(select).getAllByRole('option')[1] as HTMLOptionElement).value);
    await user.type(within(dialog).getByLabelText('Что рекламируете'), 'Кофейня, обзор меню');
    await user.type(within(dialog).getByLabelText('Задача блогеру'), 'Обзор нового меню, ссылка на сайт в описании.');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить заявку' }));

    expect(await screen.findByText('Заявка у блогера', { selector: 'h2' })).toBeInTheDocument();
    expect(screen.getByText('Наличными')).toBeInTheDocument();
    expect(screen.getByText(/передаёте блогеру сами/)).toBeInTheDocument();
  });

  it('блогер принял, а денег не хватило — компания видит срок и ссылку на пополнение', async () => {
    const order = mockOrder({ status: 'awaitingPayment' });
    await signIn('company@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByRole('heading', { name: 'Блогер принял заявку — оплатите' })).toBeInTheDocument();
    expect(await screen.findByText(/не хватает/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Пополнить баланс' })).toHaveAttribute('href', '/wallet');
    expect(screen.getByRole('button', { name: /^Оплатить 1\s200\s000\sсум$/ })).toBeDisabled();
  });

  it('большой календарь: места по дням для формата, щелчок по дню открывает заявку с этим днём', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    await signIn('company@example.com');
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices`);

    await user.click(await screen.findByRole('button', { name: 'Развернуть: места по дням' }));
    const big = await screen.findByRole('dialog', { name: 'Свободные места по дням' });
    await user.selectOptions(within(big).getByLabelText('Площадка и формат'), within(big).getByRole('option', { name: /Сторис — до 3 в день/ }));
    const free = within(big).getAllByRole('button', { name: /свободно 3 из 3/ });
    const first = free[0];
    if (!first) throw new Error('Нет свободных дней');
    await user.click(first);

    const dialog = await screen.findByRole('dialog', { name: 'Заявка на размещение' });
    const select = within(dialog).getByLabelText<HTMLSelectElement>('День выхода');
    expect(select.value).not.toBe('');
    expect(within(select).getByRole('option', { selected: true })).toHaveTextContent(/свободно 3 из 3/);
  });

  it('гость видит, что для заказа нужно войти как компания', async () => {
    await startSession();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices`);
    expect(await screen.findByRole('link', { name: 'войдите' })).toHaveAttribute(
      'href',
      `/login?returnTo=${encodeURIComponent(`/bloggers/${DEMO_BLOGGER_ID}`)}`,
    );
    expect(screen.queryByRole('button', { name: /^Заказать/ })).not.toBeInTheDocument();
  });

  it('блогер принимает заказ, в день выхода присылает ссылку; компания подтверждает', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    const order = mockOrder({ publishOn: today() });
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByRole('heading', { name: 'Новая заявка — ответьте' })).toBeInTheDocument();
    expect(screen.getByText('Кофейня, сезонное меню')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: '+998 90 123 45 67' })).toHaveAttribute('href', 'tel:+998901234567');
    expect(screen.getByText('Вам на баланс')).toBeInTheDocument();
    expect(screen.getByText(/после сбора платформы 12\s000\sсум/)).toBeInTheDocument();
    expect(screen.getByText(/Отметьте публикацию как рекламу: пометка «Реклама»/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Принять заявку' }));

    expect(await screen.findByRole('heading', { name: 'Сегодня день выхода' })).toBeInTheDocument();
    await user.type(screen.getByLabelText('Ссылка на пост'), 'https://example.com/post');
    await user.click(screen.getByRole('button', { name: 'Отправить на проверку' }));
    expect(await screen.findByText('Ссылка на пост на площадке, начинается с https://.')).toBeInTheDocument();

    await user.clear(screen.getByLabelText('Ссылка на пост'));
    await user.type(screen.getByLabelText('Ссылка на пост'), 'https://t.me/dilnoza_eats/120');
    await user.click(screen.getByRole('button', { name: 'Отправить на проверку' }));
    expect(await screen.findByRole('heading', { name: 'Ждём проверки заказчика' })).toBeInTheDocument();
  });

  it('компания подтверждает вышедший пост', async () => {
    const user = userEvent.setup();
    const order = mockOrder({ status: 'published', publicationUrl: 'https://t.me/dilnoza_eats/120' });
    await signIn('company@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByRole('heading', { name: 'Пост вышел — проверьте' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /https:\/\/t\.me\/dilnoza_eats\/120/ })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Подтвердить пост' }));
    expect(await screen.findByRole('heading', { name: 'Заказ выполнен' })).toBeInTheDocument();
  });

  it('блогер добавляет завершённую сделку в свои работы — один раз', async () => {
    const user = userEvent.setup();
    const order = mockOrder({ status: 'completed', publicationUrl: 'https://t.me/dilnoza_eats/120' });
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Добавить в мои работы' }));
    expect(await screen.findByText(/Пост в ваших работах/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Посмотреть в профиле' })).toHaveAttribute('href', '/blogger');
  });

  it('блогер отказывается с причиной', async () => {
    const user = userEvent.setup();
    const order = mockOrder();
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Отказаться' }));
    const dialog = await screen.findByRole('dialog', { name: 'Отказаться от заявки?' });
    await user.click(within(dialog).getByRole('button', { name: 'Отказаться' }));
    expect(within(dialog).getByText('Коротко объясните заказчику, почему не получится.')).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText('Причина для заказчика'), 'В этот день уже есть интеграция.');
    await user.click(within(dialog).getByRole('button', { name: 'Отказаться' }));

    expect(await screen.findByRole('heading', { name: 'Отклонена' })).toBeInTheDocument();
    expect(screen.getByText('Причина: В этот день уже есть интеграция.')).toBeInTheDocument();
  });

  it('список вкладками: сначала то, где ход за мной, с тем, что сделать', async () => {
    const user = userEvent.setup();
    mockOrder({ status: 'published', paymentDue: false, autoCompleteAt: new Date(Date.now() + 48 * 3_600_000).toISOString() });
    mockOrder({ status: 'awaitingBlogger' });
    mockOrder({ status: 'completed', paymentDue: false, closedAt: new Date().toISOString() });
    await signIn('company@example.com');
    renderApp('/orders');

    const action = await screen.findByRole('tab', { name: /Нужно ваше действие/ });
    expect(action).toHaveAttribute('aria-selected', 'true');
    expect(action).toHaveTextContent('1');
    const panel = screen.getByRole('tabpanel');
    expect(within(panel).getByText('Проверьте пост')).toBeInTheDocument();
    expect(within(panel).getByText(/потом засчитается сам/)).toBeInTheDocument();
    expect(within(panel).queryByText('Ждём ответа блогера')).not.toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: /В работе/ }));
    expect(within(screen.getByRole('tabpanel')).getByText('Ждём ответа блогера')).toBeInTheDocument();
    expect(within(screen.getByRole('tabpanel')).getByText(/^до /)).toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: /Закрытые/ }));
    expect(within(screen.getByRole('tabpanel')).getByText('Выполнен')).toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: /Все/ }));
    expect(screen.getByRole('region', { name: /Нужно ваше действие/ })).toBeInTheDocument();
    expect(screen.getByRole('region', { name: /В работе/ })).toBeInTheDocument();
    expect(screen.getByRole('region', { name: /Закрытые/ })).toBeInTheDocument();
  });

  it('блогер: заявка со сроком меньше суток — сверху и срочно; запланированный пост — «В работе»', async () => {
    const user = userEvent.setup();
    mockOrder({ companyName: 'Yashil Bog', publishOn: today(), respondBy: new Date(Date.now() + 3 * 3_600_000 + 60_000).toISOString() });
    mockOrder({ companyName: 'Non Uyi', status: 'accepted', paymentDue: false });
    await signIn('blogger@example.com');
    renderApp('/orders');

    const urgent = await screen.findByRole('link', { name: /Yashil Bog/ });
    expect(within(urgent).getByText('Ответьте на заявку')).toBeInTheDocument();
    expect(within(urgent).getByText(/осталось 3 ч/)).toBeInTheDocument();
    expect(urgent).toHaveClass('order-row--urgent');
    expect(screen.queryByRole('link', { name: /Non Uyi/ })).not.toBeInTheDocument();
    expect(await screen.findByRole('link', { name: /^Заказы, ждут вашего действия:\s*1$/ })).toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: /В работе/ }));
    const planned = screen.getByRole('link', { name: /Non Uyi/ });
    expect(within(planned).getByText('Пост запланирован')).toBeInTheDocument();
    expect(within(planned).getByText(/^выложить /)).toBeInTheDocument();
  });

  it('нечего делать — открывается «В работе», а пустая вкладка объясняет, что сюда попадёт', async () => {
    const user = userEvent.setup();
    mockOrder({ status: 'awaitingBlogger' });
    await signIn('company@example.com');
    renderApp('/orders');

    expect(await screen.findByRole('tab', { name: /В работе/ })).toHaveAttribute('aria-selected', 'true');
    await user.click(screen.getByRole('tab', { name: /Нужно ваше действие/ }));
    expect(screen.getByText('Сейчас ничего не ждёт вашего действия')).toBeInTheDocument();
  });
});
