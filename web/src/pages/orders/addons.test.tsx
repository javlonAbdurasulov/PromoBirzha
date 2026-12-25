import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_COMPANY_ID, mockAddon, mockBalance, mockOrder } from '@/mocks/payments';
import { mockPersonalPrice } from '@/mocks/personalPrices';
import { DEMO_BLOGGER_ID, DEMO_COMPANY_ID, demoTelegramId, findChannelOwner, mockVerifiedBlogger } from '@/mocks/profiles';
import { startSession } from '@/shared/auth';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('@/pages/orders/OrderPage'));

const COMPANY = 'company@example.com';
const BLOGGER = 'blogger@example.com';
const plain = (text: string | null | undefined) => (text ?? '').replace(/\s/g, ' ');

async function open(path: string, email: string) {
  mockSignedIn(email);
  await startSession();
  return renderApp(path);
}
const card = async () => (await screen.findByRole('heading', { name: 'Допы' })).parentElement as HTMLElement;

describe('допы к заказу', () => {
  it('блогер предлагает доп: цена заказа пока прежняя, доп можно забрать', async () => {
    const user = userEvent.setup();
    const order = mockOrder({ status: 'accepted' });
    await open(`/orders/${order.id}`, BLOGGER);
    await user.click(await screen.findByRole('button', { name: 'Предложить доп' }));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));
    expect(within(dialog).getByText(/Напишите, что нужно добавить/)).toBeInTheDocument();
    await user.type(within(dialog).getByLabelText('Что добавить'), 'Сторис на следующий день');
    await user.type(within(dialog).getByLabelText('Сумма, сум'), '200000');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const addons = await card();
    expect(within(addons).getByText('Сторис на следующий день')).toBeInTheDocument();
    expect(within(addons).getByText(/Ждём ответа, предложили вы/)).toBeInTheDocument();
    expect(screen.queryByText(/вместе с допами/)).not.toBeInTheDocument();
    await user.click(within(addons).getByRole('button', { name: 'Забрать доп' }));
    expect(await within(addons).findByText(/Забрали/)).toBeInTheDocument();
  });

  it('заказчик соглашается: на кнопке сумма, цена заказа растёт', async () => {
    const user = userEvent.setup();
    mockBalance(MOCK_COMPANY_ID, 300_000);
    const order = mockOrder({ status: 'accepted', addons: [mockAddon()] });
    await open(`/orders/${order.id}`, COMPANY);
    const accept = await screen.findByRole('button', { name: /Доплатить/ });
    expect(plain(accept.textContent)).toContain('200 000 сум');
    await user.click(accept);
    await waitFor(async () => expect(plain((await screen.findByLabelText('Условия')).textContent)).toContain('1 400 000 сум — вместе с допами'));
    expect(screen.getByText(/Принят, предложил блогер/)).toBeInTheDocument();
  });

  it('не хватает денег — ссылка на пополнение, доп остаётся', async () => {
    const user = userEvent.setup();
    const order = mockOrder({ status: 'accepted', addons: [mockAddon()] });
    await open(`/orders/${order.id}`, COMPANY);
    await user.click(await screen.findByRole('button', { name: /Доплатить/ }));
    expect(await screen.findByRole('link', { name: 'Пополнить баланс' })).toHaveAttribute('href', '/wallet');
    expect(screen.getByRole('button', { name: /Доплатить/ })).toBeInTheDocument();
  });

  it('доп без ответа виден в «Заказах» как ваше дело, а после ссылки на пост закрыт', async () => {
    mockOrder({ status: 'accepted', addons: [mockAddon()] });
    const published = mockOrder({ status: 'published', addons: [mockAddon()] });
    const { router } = await open('/orders', COMPANY);
    expect((await screen.findAllByText('Ответьте на доп')).length).toBe(1);
    await router.navigate(`/orders/${published.id}`);
    expect(await within(await card()).findByText(/Закрылся без ответа/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Предложить доп' })).not.toBeInTheDocument();
  });
});

describe('персональная цена', () => {
  it('заказчик видит свою цену вместо прайса и заказывает по ней', async () => {
    const user = userEvent.setup();
    mockPersonalPrice({ customerProfileId: DEMO_COMPANY_ID, channelId: demoTelegramId(), price: { amount: '50000000', currency: 'UZS' } });
    await open(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices`, COMPANY);
    const note = await screen.findByText(/цена для вас, в прайсе/);
    expect(plain(note.parentElement?.textContent)).toContain('500 тыс. сум');
    const row = note.closest('li');
    if (!row) throw new Error('Нет строки цены');
    await user.click(within(row).getByRole('button', { name: /Заказать/ }));
    expect(plain((await screen.findByText(/персональную цену/)).textContent)).toContain('500 000 сум вместо');
  });

  it('другим её не видно', async () => {
    mockPersonalPrice({ customerProfileId: 'другая-компания', channelId: demoTelegramId(), price: { amount: '50000000', currency: 'UZS' } });
    await open(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices`, COMPANY);
    await screen.findAllByRole('button', { name: /Заказать/ });
    expect(screen.queryByText(/цена для вас/)).not.toBeInTheDocument();
  });

  it('блогер назначает цену ниже прайса прошлому заказчику и убирает её', async () => {
    const user = userEvent.setup();
    const profile = mockVerifiedBlogger('0190f7a4-0000-7000-8000-000000000001');
    expect(findChannelOwner(profile.channels[0]?.id ?? '')).toBeTruthy();
    mockOrder({ status: 'completed' });
    await open('/offers', BLOGGER);
    await user.click(await screen.findByRole('button', { name: 'Персональная цена: Kofe Lab' }));
    const dialog = await screen.findByRole('dialog');
    const field = await within(dialog).findByLabelText('Цена для этого заказчика, сум');
    await user.type(field, '900000000');
    await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));
    expect(within(dialog).getByText('Персональная цена должна быть ниже прайса.')).toBeInTheDocument();
    await user.clear(field);
    await user.type(field, '100000');
    await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));
    const list = await screen.findByRole('list', { name: 'Персональные цены: Kofe Lab' });
    expect(plain(list.textContent)).toContain('100 000 сум');
    await user.click(within(list).getByRole('button', { name: /Убрать персональную цену/ }));
    await waitFor(() => expect(screen.queryByRole('list', { name: 'Персональные цены: Kofe Lab' })).not.toBeInTheDocument());
  });
});
