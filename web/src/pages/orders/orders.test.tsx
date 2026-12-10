import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_COMPANY_ID, mockBalance, mockOrder } from '@/mocks/payments';
import { DEMO_BLOGGER_ID } from '@/mocks/profiles';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

const today = () => {
  const now = new Date(Date.now() + 5 * 3_600_000);
  return now.toISOString().slice(0, 10);
};

async function signIn(email: string) {
  mockSignedIn(email);
  await startSession();
}

describe('заказы', () => {
  it('компания заказывает пост из профиля блогера: день, задача, оплата', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    await signIn('company@example.com');
    const { router } = renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);

    await user.click(await screen.findByRole('button', { name: 'Заказать: Пост в канале, закреп 24 ч, не удалять 7 дней' }));
    const dialog = await screen.findByRole('dialog', { name: 'Заказ размещения' });
    expect(within(dialog).getByText(/спишутся с баланса и будут заморожены/)).toBeInTheDocument();
    expect(within(dialog).getByText(/пометкой «Реклама» и названием вашей компании/)).toBeInTheDocument();

    await user.click(within(dialog).getByRole('button', { name: /^Оплатить 1\s200\s000\sсум$/ }));
    expect(within(dialog).getByText('Выберите день выхода.')).toBeInTheDocument();

    const select = within(dialog).getByLabelText('День выхода');
    const firstDay = within(select).getAllByRole('option')[1] as HTMLOptionElement;
    await user.selectOptions(select, firstDay.value);
    await user.type(within(dialog).getByLabelText('Задача блогеру'), 'Расскажите о новом меню и дайте ссылку на сайт.');
    await user.click(within(dialog).getByRole('button', { name: /^Оплатить 1\s200\s000\sсум$/ }));

    expect(await screen.findByText('Ждём ответа блогера', { selector: 'h2' })).toBeInTheDocument();
    expect(router.state.location.pathname).toMatch(/^\/orders\//);
    expect(screen.getByText(/^1\s200\s000\sсум заморожены на платформе/)).toBeInTheDocument();
  });

  it('часть цены наличными: платит через сайт только остаток, наличные — вне платформы', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 2_000_000);
    await signIn('company@example.com');
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);

    await user.click(await screen.findByRole('button', { name: /^Заказать: Reels, .*из цены 1\s000\s000\sсум наличными/ }));
    const dialog = await screen.findByRole('dialog', { name: 'Заказ размещения' });
    expect(within(dialog).getByText(/платформа эту часть не гарантирует/)).toBeInTheDocument();

    const select = within(dialog).getByLabelText('День выхода');
    await user.selectOptions(select, (within(select).getAllByRole('option')[1] as HTMLOptionElement).value);
    await user.type(within(dialog).getByLabelText('Задача блогеру'), 'Обзор нового меню, ссылка на сайт в описании.');
    await user.click(within(dialog).getByRole('button', { name: /^Оплатить 1\s500\s000\sсум$/ }));

    expect(await screen.findByText('Ждём ответа блогера', { selector: 'h2' })).toBeInTheDocument();
    expect(screen.getByText('Наличными')).toBeInTheDocument();
    expect(screen.getByText(/передаёте блогеру сами/)).toBeInTheDocument();
    expect(screen.getByText(/^1\s500\s000\sсум заморожены на платформе/)).toBeInTheDocument();
  });

  it('не хватает денег — кнопка оплаты недоступна и есть ссылка на пополнение', async () => {
    await signIn('company@example.com');
    const user = userEvent.setup();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);

    await user.click(await screen.findByRole('button', { name: /^Заказать: Пост в канале/ }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText(/не хватает/)).toBeInTheDocument();
    expect(within(dialog).getByRole('link', { name: 'Пополнить баланс' })).toHaveAttribute('href', '/wallet');
    expect(within(dialog).getByRole('button', { name: /^Оплатить 1\s200\s000\sсум$/ })).toBeDisabled();
  });

  it('гость видит, что для заказа нужно войти как компания', async () => {
    await startSession();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);
    expect(await screen.findByRole('link', { name: 'войдите' })).toHaveAttribute(
      'href',
      `/login?returnTo=${encodeURIComponent(`/bloggers/${DEMO_BLOGGER_ID}`)}`,
    );
    expect(screen.queryByRole('button', { name: /^Заказать/ })).not.toBeInTheDocument();
  });

  it('блогер принимает заказ, в день выхода присылает ссылку; компания подтверждает', async () => {
    const user = userEvent.setup();
    const order = mockOrder({ publishOn: today() });
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    expect(await screen.findByRole('heading', { name: 'Новый заказ — ответьте' })).toBeInTheDocument();
    expect(screen.getByText('Вам на баланс')).toBeInTheDocument();
    expect(screen.getByText(/после сбора платформы 12\s000\sсум/)).toBeInTheDocument();
    expect(screen.getByText(/Отметьте публикацию как рекламу: пометка «Реклама»/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Принять заказ' }));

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

  it('блогер отказывается с причиной', async () => {
    const user = userEvent.setup();
    const order = mockOrder();
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    await user.click(await screen.findByRole('button', { name: 'Отказаться' }));
    const dialog = await screen.findByRole('dialog', { name: 'Отказаться от заказа?' });
    await user.click(within(dialog).getByRole('button', { name: 'Отказаться' }));
    expect(within(dialog).getByText('Коротко объясните заказчику, почему не получится.')).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText('Причина для заказчика'), 'В этот день уже есть интеграция.');
    await user.click(within(dialog).getByRole('button', { name: 'Отказаться' }));

    expect(await screen.findByRole('heading', { name: 'Блогер отказался' })).toBeInTheDocument();
    expect(screen.getByText('Причина: В этот день уже есть интеграция.')).toBeInTheDocument();
  });

  it('список: сначала заказы, где ход за мной', async () => {
    mockOrder({ status: 'published' });
    mockOrder({ status: 'awaitingBlogger' });
    mockOrder({ status: 'completed' });
    await signIn('company@example.com');
    renderApp('/orders');

    const mine = await screen.findByRole('region', { name: /Ждут вашего действия/ });
    expect(within(mine).getByText('Пост вышел, нужна проверка')).toBeInTheDocument();
    expect(within(screen.getByRole('region', { name: /В работе/ })).getByText('Ждёт ответа блогера')).toBeInTheDocument();
    expect(within(screen.getByRole('region', { name: /Закрытые/ })).getByText('Выполнен')).toBeInTheDocument();
  });
});
