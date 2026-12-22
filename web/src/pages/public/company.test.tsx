import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { mockSignedIn } from '@/mocks/auth';
import { mockOrder } from '@/mocks/payments';
import { DEMO_COMPANY_ID } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { mockCompanyReviews } from '@/mocks/trust';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

async function signIn(email: string) {
  mockSignedIn(email);
  await startSession();
}

describe('страница компании', () => {
  it('блогер из заявки открывает страницу компании и возвращается к заказу', async () => {
    const user = userEvent.setup();
    mockCompanyReviews(DEMO_COMPANY_ID, [5, 4]);
    const order = mockOrder();
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);

    const terms = await screen.findByLabelText('Условия');
    // Решить, брать ли заказ, можно не уходя с него: оценка и сделки — прямо под названием.
    expect(await within(terms).findByText(/из 5 — 2 отзыва, 2 выполненные сделки/)).toHaveTextContent('4,5');
    await user.click(within(terms).getByRole('link', { name: 'Kofe Lab' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Kofe Lab' })).toBeInTheDocument();
    expect(screen.getByText('Кофейни, Ташкент')).toBeInTheDocument();
    expect(screen.getByText(/обжариваем зерно сами/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /^kofelab\.example/ })).toHaveAttribute('href', 'https://kofelab.example/');
    expect(screen.getByText('с декабря 2026')).toBeInTheDocument();
    expect(screen.queryByText(/\+998/)).not.toBeInTheDocument();
    const reviews = screen.getByRole('region', { name: /Отзывы блогеров/ });
    expect(within(reviews).getByText('@blogger_1')).toBeInTheDocument();

    expect(screen.getByRole('link', { name: 'Заказ' })).toHaveAttribute('href', `/orders/${order.id}`);
  });

  it('новая компания — «новая на платформе», а не ноль звёзд', async () => {
    await signIn('blogger@example.com');
    renderApp(`/companies/${DEMO_COMPANY_ID}`);
    expect(await screen.findByText('Новая на платформе, сделок пока нет')).toBeInTheDocument();
    expect(screen.getByText(/Их оставляют блогеры после выполненного заказа/)).toBeInTheDocument();
  });

  it('все отзывы блогеров листаются по страницам', async () => {
    const user = userEvent.setup();
    mockCompanyReviews(DEMO_COMPANY_ID, [5, 5, 4, 5, 3, 5, 4, 5, 5, 5, 4]);
    await signIn('blogger@example.com');
    renderApp(`/companies/${DEMO_COMPANY_ID}`);

    const reviews = await screen.findByRole('region', { name: /Отзывы блогеров/ });
    await user.click(within(reviews).getByRole('button', { name: 'Все отзывы (11)' }));
    expect(await within(reviews).findByText('@blogger_10')).toBeInTheDocument();
    await user.click(within(reviews).getByRole('button', { name: 'Следующие' }));
    expect(await within(reviews).findByText('@blogger_1')).toBeInTheDocument();
    expect(within(reviews).getAllByRole('listitem')).toHaveLength(1);
  });

  it('компания смотрит свою страницу глазами блогера', async () => {
    const user = userEvent.setup();
    await signIn('company@example.com');
    renderApp('/company');
    await user.type(await screen.findByLabelText('Название'), 'Non Uyi');
    await user.type(screen.getByLabelText('Сфера'), 'Пекарня');
    await user.type(screen.getByLabelText('Телефон для связи'), '+998 90 123 45 67');
    await user.click(screen.getByRole('button', { name: 'Создать профиль' }));
    await user.click(await screen.findByRole('link', { name: 'Как видят блогеры' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Non Uyi' })).toBeInTheDocument();
    expect(screen.getByText(/Так вашу страницу видят блогеры/)).toBeInTheDocument();
    expect(screen.queryByText(/90 123 45 67/)).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Изменить профиль' })).toHaveAttribute('href', '/company');
  });

  it('гостя просим войти', async () => {
    await startSession();
    renderApp(`/companies/${DEMO_COMPANY_ID}`);
    expect(await screen.findByRole('heading', { name: /Вход|Войти/ })).toBeInTheDocument();
  });

  it('несуществующая компания — «не найдена»', async () => {
    await signIn('blogger@example.com');
    renderApp('/companies/0190f7a4-6666-7000-8000-00000000dead');
    expect(await screen.findByText('Компания не найдена')).toBeInTheDocument();
  });

  it('страница компании не загрузилась — в заказе остаётся название без ссылки', async () => {
    server.use(http.get('/api/companies/:id', () => new HttpResponse(null, { status: 404 })));
    const order = mockOrder();
    await signIn('blogger@example.com');
    renderApp(`/orders/${order.id}`);
    const terms = await screen.findByLabelText('Условия');
    expect(within(terms).getByText('Kofe Lab')).toBeInTheDocument();
    expect(within(terms).queryByRole('link', { name: 'Kofe Lab' })).not.toBeInTheDocument();
  });
});
