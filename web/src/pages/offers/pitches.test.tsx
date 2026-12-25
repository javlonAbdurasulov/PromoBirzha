import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { MOCK_BLOGGER_ID, MOCK_COMPANY_ID, mockBalance, mockOrder } from '@/mocks/payments';
import { mockOffer } from '@/mocks/offers';
import { mockPitch, mockPitchTerms } from '@/mocks/pitches';
import { DEMO_COMPANY_ID, mockVerifiedBlogger } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('./PitchPage'));

async function open(path: string, email: string) {
  mockSignedIn(email);
  await startSession();
  return renderApp(path);
}
const COMPANY = 'company@example.com';
const BLOGGER = 'blogger@example.com';
const plain = (element: HTMLElement) => (element.textContent ?? '').replace(/\s/g, ' ');

describe('предложения блогеров', () => {
  it('блогер предлагает рекламу со страницы компании: своя цена и свободный день', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    const { router } = await open(`/companies/${DEMO_COMPANY_ID}`, BLOGGER);
    await user.click(await screen.findByRole('button', { name: 'Предложить рекламу' }));
    const dialog = await screen.findByRole('dialog', { name: 'Предложить рекламу: Kofe Lab' });
    await user.click(await within(dialog).findByRole('button', { name: 'Отправить' }));
    expect(within(dialog).getByText('Укажите цену в сумах.')).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText('Что предлагаете'), 'Обзор нового меню');
    await user.type(within(dialog).getByLabelText('Подробности'), 'Приду, попробую и расскажу подписчикам.');
    await user.type(within(dialog).getByLabelText('Ваша цена, сум'), '1500000');
    const day = within(dialog).getAllByRole('option').find((option) => (option as HTMLOptionElement).value);
    if (!day) throw new Error('Нет свободных дней');
    await user.selectOptions(within(dialog).getByLabelText('День выхода'), day);
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(router.state.location.pathname).toMatch(/^\/pitches\//));
    expect(await screen.findByRole('heading', { name: 'Ждём ответа: Kofe Lab' })).toBeInTheDocument();
  });

  it('без подтверждённой площадки — объяснение и ссылка, а не форма', async () => {
    const user = userEvent.setup();
    await open(`/companies/${DEMO_COMPANY_ID}`, BLOGGER);
    await user.click(await screen.findByRole('button', { name: 'Предложить рекламу' }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByRole('link', { name: 'Площадки и цены' })).toHaveAttribute('href', '/blogger/channels');
    expect(within(dialog).getByRole('button', { name: 'Отправить' })).toBeDisabled();
  });

  it('компания называет свою цену; те же условия отправить нельзя', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    const pitch = mockPitch();
    await open(`/pitches/${pitch.id}`, COMPANY);
    await user.click(await screen.findByRole('button', { name: 'Назвать свои условия' }));
    const price = await screen.findByLabelText('Цена, сум');
    await user.click(screen.getByRole('button', { name: 'Предложить' }));
    expect(screen.getByText(/Это те же условия/)).toBeInTheDocument();
    await user.clear(price);
    await user.type(price, '1200000');
    await user.type(screen.getByLabelText('Сообщение'), 'Столько можем');
    await user.click(screen.getByRole('button', { name: 'Предложить' }));
    expect(plain(await screen.findByText(/сразу заморозятся на вашем балансе/))).toContain('1 200 000 сум');
  });

  it('блогер соглашается на цену компании — открывается заказ по этой цене', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    mockBalance(MOCK_COMPANY_ID, 5_000_000);
    const pitch = mockPitch();
    mockPitchTerms(pitch.id, 'company', 1_200_000, 'Столько можем');
    const { router } = await open(`/pitches/${pitch.id}`, BLOGGER);
    expect(plain(await screen.findByRole('heading', { name: /Kofe Lab предлагает/ }))).toContain('1 200 000 сум');
    expect(within(screen.getByRole('list', { name: 'Как договаривались' })).getAllByRole('listitem')).toHaveLength(2);
    await user.click(screen.getByRole('button', { name: 'Согласиться' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Согласиться' }));
    await waitFor(() => expect(router.state.location.pathname).toMatch(/^\/orders\//));
    expect(await screen.findByRole('heading', { name: 'О чём договорились' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Открыть предложение' })).toHaveAttribute('href', `/pitches/${pitch.id}`);
  });

  it('условия сменились, пока окно было открыто, — согласие не проходит, видна причина', async () => {
    const user = userEvent.setup();
    const pitch = mockPitch();
    let asked: unknown;
    server.use(
      http.post('/api/pitches/:id/accept', async ({ request }) => {
        asked = await request.json();
        return HttpResponse.json(
          { status: 409, title: 'Условия уже изменились — проверьте, что на странице сейчас.', code: 'pitch.changed' },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        );
      }),
    );
    const { router } = await open(`/pitches/${pitch.id}`, COMPANY);
    await user.click(await screen.findByRole('button', { name: 'Согласиться' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Согласиться' }));
    expect(await screen.findByText(/Условия уже изменились/)).toBeInTheDocument();
    expect(asked).toEqual({ round: 1 });
    expect(router.state.location.pathname).toBe(`/pitches/${pitch.id}`);
  });

  it('в одном списке обе стороны; прошлому заказчику можно предложить сразу', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    mockOffer();
    mockPitch();
    mockOrder({ status: 'completed', closedAt: new Date().toISOString() });
    await open('/offers', BLOGGER);
    const list = await screen.findByRole('region', { name: 'Открытые' });
    // Сверху — где ждут его ответа, хотя своё предложение не старше.
    const rows = within(list).getAllByRole('listitem');
    expect(rows).toHaveLength(2);
    expect(rows[0]).toHaveTextContent('Ждёт вашего ответа');
    expect(rows[1]).toHaveTextContent('Ждём ответа');
    const customers = await screen.findByRole('region', { name: 'Ваши заказчики' });
    expect(within(customers).getByText('1 сделка с вами')).toBeInTheDocument();
    await user.click(within(customers).getByRole('button', { name: 'Предложить рекламу: Kofe Lab' }));
    expect(await screen.findByRole('dialog', { name: 'Предложить рекламу: Kofe Lab' })).toBeInTheDocument();
  });

  it('компания не указала цену: блогер называет свою, день — позже', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    const offer = mockOffer();
    const { router } = await open(`/offers/${offer.id}`, BLOGGER);
    await user.click(await screen.findByRole('button', { name: 'Назвать свою цену' }));
    const dialog = await screen.findByRole('dialog', { name: 'Ваша цена для Kofe Lab' });
    expect(await within(dialog).findByText(/Компания не указала бюджет/)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText('Подробности')).not.toBeInTheDocument();
    await user.type(within(dialog).getByLabelText('Ваша цена, сум'), '900000');
    await user.click(within(dialog).getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(router.state.location.pathname).toMatch(/^\/pitches\//));
    expect(await screen.findByText('Ещё не выбран')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Предложения компании' })).toHaveAttribute('href', `/offers/${offer.id}`);
  });

  it('бюджет компании подставляется в цену, его можно изменить', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    const offer = mockOffer({ state: 'interested', budget: { amount: '80000000', currency: 'UZS' } });
    await open(`/offers/${offer.id}`, BLOGGER);
    await user.click(await screen.findByRole('button', { name: 'Назвать свою цену' }));
    expect(plain((await screen.findByRole('dialog')).ownerDocument.body)).toContain('Бюджет компании: 800 000 сум');
    expect((await screen.findByLabelText<HTMLInputElement>('Ваша цена, сум')).value.replace(/\s/g, '')).toBe('800000');
  });

  it('без дня согласиться нельзя: компания выбирает день, и слово за блогером', async () => {
    const user = userEvent.setup();
    mockVerifiedBlogger(MOCK_BLOGGER_ID);
    const pitch = mockPitch({ publishOn: null });
    await open(`/pitches/${pitch.id}`, COMPANY);
    await user.click(await screen.findByRole('button', { name: 'Выбрать день' }));
    expect(screen.queryByRole('button', { name: 'Согласиться' })).not.toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: 'Предложить' }));
    expect(screen.getByText(/Это та же цена/)).toBeInTheDocument();
    const day = screen.getAllByRole('option').find((option) => (option as HTMLOptionElement).value);
    if (!day) throw new Error('Нет свободных дней');
    await user.selectOptions(screen.getByLabelText('День выхода'), day);
    await user.click(screen.getByRole('button', { name: 'Предложить' }));
    expect(await screen.findByText(/Если блогер согласится/)).toBeInTheDocument();
  });

  it('день заняли, пока думали, — вместо согласия выбор другого дня', async () => {
    const pitch = mockPitch({ dayTaken: true });
    await open(`/pitches/${pitch.id}`, COMPANY);
    expect(await screen.findByText(/уже занят\. Выберите день/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Согласиться' })).not.toBeInTheDocument();
  });

  it('в разговоре у компании кнопки с ценой нет', async () => {
    const offer = mockOffer({ state: 'interested' });
    await open(`/offers/${offer.id}`, COMPANY);
    expect(await screen.findByRole('button', { name: 'Завершить разговор' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Назвать свою цену' })).not.toBeInTheDocument();
  });
});
