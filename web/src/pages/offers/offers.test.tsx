import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { mockOffer, mockOfferMessage } from '@/mocks/offers';
import { DEMO_BLOGGER_ID } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('@/pages/public/BloggerPublicPage'));

async function open(path: string, email: string) {
  mockSignedIn(email);
  await startSession();
  return renderApp(path);
}
const COMPANY = 'company@example.com';
const BLOGGER = 'blogger@example.com';

describe('предложения', () => {
  it('компания отправляет предложение из профиля; бюджет можно не указывать', async () => {
    const user = userEvent.setup();
    let sent: unknown;
    server.events.on('request:start', ({ request }) => {
      if (request.method === 'POST' && request.url.endsWith('/api/offers')) void request.clone().json().then((body: unknown) => (sent = body));
    });
    const { router } = await open(`/bloggers/${DEMO_BLOGGER_ID}`, COMPANY);
    await user.click(await screen.findByRole('button', { name: 'Предложить сотрудничество' }));
    const dialog = await screen.findByRole('dialog', { name: 'Предложение для @dilnoza_eats' });
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));
    expect(within(dialog).getByText(/Коротко, о чём предложение/)).toBeInTheDocument();

    await user.selectOptions(within(dialog).getByLabelText('Что предлагаете'), 'Баннер');
    await user.type(within(dialog).getByLabelText('Коротко о предложении'), 'Ссылка на меню в описании');
    await user.type(within(dialog).getByLabelText('Подробности'), 'На месяц, картинку и ссылку пришлём сами.');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(router.state.location.pathname).toMatch(/^\/offers\//));
    expect(sent).toMatchObject({ kind: 'banner', budget: null, bloggerProfileId: DEMO_BLOGGER_ID });
    expect(await screen.findByRole('heading', { name: 'Ждём ответа блогера' })).toBeInTheDocument();
    server.events.removeAllListeners();
  });

  it('обычную рекламу тоже можно предложить — без цены или со своей', async () => {
    const user = userEvent.setup();
    let sent: unknown;
    server.events.on('request:start', ({ request }) => {
      if (request.method === 'POST' && request.url.endsWith('/api/offers')) void request.clone().json().then((body: unknown) => (sent = body));
    });
    await open(`/bloggers/${DEMO_BLOGGER_ID}`, COMPANY);
    await user.click(await screen.findByRole('button', { name: 'Предложить сотрудничество' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByLabelText('Что предлагаете')).toHaveDisplayValue('Обычная реклама');
    await user.type(within(dialog).getByLabelText('Коротко о предложении'), 'Пост о новом меню');
    await user.type(within(dialog).getByLabelText('Подробности'), 'Расскажите о завтраках, в январе, в Telegram.');
    await user.type(within(dialog).getByLabelText('Бюджет, сум'), '700000');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByRole('heading', { name: 'Обычная реклама' })).toBeInTheDocument();
    expect(sent).toMatchObject({ kind: 'post', budget: { amount: '70000000', currency: 'UZS' } });
    server.events.removeAllListeners();
  });

  it('отказ сервера виден в форме, текст остаётся', async () => {
    const user = userEvent.setup();
    mockOffer();
    await open(`/bloggers/${DEMO_BLOGGER_ID}`, COMPANY);
    await user.click(await screen.findByRole('button', { name: 'Предложить сотрудничество' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Коротко о предложении'), 'Ещё одно предложение');
    await user.type(within(dialog).getByLabelText('Подробности'), 'Расскажите о нас ещё раз, пожалуйста.');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));
    expect(await within(dialog).findByText(/Этому блогеру вы уже писали/)).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Коротко о предложении')).toHaveValue('Ещё одно предложение');
  });

  it('блогер отвечает «Интересно» — появляются телефон и переписка, а до этого их нет', async () => {
    const user = userEvent.setup();
    mockOffer();
    await open('/offers', BLOGGER);
    const list = await screen.findByRole('region', { name: 'Открытые' });
    expect(within(list).getByText('Ждёт вашего ответа')).toBeInTheDocument();
    await user.click(within(list).getByRole('link', { name: /Лицо кофейни/ }));

    await screen.findByRole('heading', { name: 'Вам интересно?' });
    expect(screen.queryByText('Телефон')).not.toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Переписка' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Интересно' }));
    expect(await screen.findByRole('link', { name: '+998 90 123 45 67' })).toHaveAttribute('href', 'tel:+998901234567');

    await user.type(screen.getByLabelText('Сообщение'), 'Можно созвониться завтра?{Enter}');
    const messages = await screen.findByRole('list', { name: 'Сообщения' });
    expect(within(messages).getByText('Можно созвониться завтра?')).toBeInTheDocument();
    expect(screen.getByLabelText('Сообщение')).toHaveValue('');
  });

  it('сообщение не отправилось — текст остаётся, повтор уходит с тем же ключом', async () => {
    const user = userEvent.setup();
    const offer = mockOffer({ state: 'interested' });
    const keys: string[] = [];
    server.use(
      http.post('/api/offers/:id/messages', async ({ request }) => {
        const body = (await request.json()) as { clientId: string; text: string };
        keys.push(body.clientId);
        if (keys.length === 1) return new HttpResponse(null, { status: 500 });
        return HttpResponse.json({ id: 'm1', side: 'company', text: body.text, createdAt: new Date().toISOString() });
      }),
    );
    await open(`/offers/${offer.id}`, COMPANY);
    await user.type(await screen.findByLabelText('Сообщение'), 'Добрый день!');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(screen.getByLabelText('Сообщение')).toHaveValue('Добрый день!');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByRole('list', { name: 'Сообщения' })).toHaveTextContent('Добрый день!');
    expect(keys[1]).toBe(keys[0]);
  });

  it('блогер отклоняет с причиной', async () => {
    const user = userEvent.setup();
    const offer = mockOffer();
    await open(`/offers/${offer.id}`, BLOGGER);
    await user.click(await screen.findByRole('button', { name: 'Отклонить' }));
    const dialog = await screen.findByRole('dialog', { name: 'Отклонить предложение?' });
    await user.type(within(dialog).getByLabelText('Причина'), 'Не пью кофе');
    await user.click(within(dialog).getByRole('button', { name: 'Отклонить' }));
    expect(await screen.findByRole('heading', { name: 'Предложение закрыто' })).toBeInTheDocument();
    expect(screen.getByText('Причина: Не пью кофе')).toBeInTheDocument();
  });

  it('компания видит, почему не подошло', async () => {
    const offer = mockOffer({ state: 'declined', declineReason: 'Не пью кофе' });
    await open(`/offers/${offer.id}`, COMPANY);
    expect(await screen.findByText('Блогеру это предложение не подошло.')).toBeInTheDocument();
    expect(screen.getByText('Причина: Не пью кофе')).toBeInTheDocument();
  });

  it('новые сообщения видны в списке; разговор можно завершить — телефон исчезает, переписка остаётся', async () => {
    const user = userEvent.setup();
    const offer = mockOffer({ state: 'interested' });
    mockOfferMessage(offer.id, 'company', 'Здравствуйте!');
    await open('/offers', BLOGGER);
    await user.click(await screen.findByRole('link', { name: /1 новое сообщение/ }));
    expect(await screen.findByText('Здравствуйте!')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Завершить разговор' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Завершить' }));
    expect(await screen.findByText('Разговор завершён, писать больше нельзя.')).toBeInTheDocument();
    expect(screen.queryByText('Телефон')).not.toBeInTheDocument();
    expect(screen.getByText('Здравствуйте!')).toBeInTheDocument();
    expect(screen.queryByLabelText('Сообщение')).not.toBeInTheDocument();
  });

  it('новая страница открывается сверху, вкладка и «Назад» прокрутку не трогают', async () => {
    const user = userEvent.setup();
    mockOffer();
    const { router } = await open('/offers', BLOGGER);
    const scroll = vi.spyOn(window, 'scrollTo');
    await user.click(await screen.findByRole('link', { name: /Лицо кофейни/ }));
    await screen.findByRole('heading', { name: 'Вам интересно?' });
    expect(scroll).toHaveBeenCalledTimes(1);
    await router.navigate(-1);
    await screen.findByRole('region', { name: 'Открытые' });
    await router.navigate('/offers?show=1');
    expect(scroll).toHaveBeenCalledTimes(1);
  });

  it('блогеру кнопки «Предложить сотрудничество» нет', async () => {
    await open(`/bloggers/${DEMO_BLOGGER_ID}`, BLOGGER);
    expect(await screen.findByRole('heading', { level: 1, name: '@dilnoza_eats' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Предложить сотрудничество' })).not.toBeInTheDocument();
  });
});
