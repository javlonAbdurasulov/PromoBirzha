import { screen, waitFor, within } from '@testing-library/react';
import { mockSignedIn } from '@/mocks/auth';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('главная', () => {
  it('гость видит, что это и как проходит сделка, и блогеров из каталога', async () => {
    await startSession();
    renderApp('/');

    expect(await screen.findByRole('heading', { level: 1, name: /Реклама у.блогеров Узбекистана/ })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Найти блогера' })).toHaveAttribute('href', '/catalog');
    expect(screen.getByRole('link', { name: 'Я блогер' })).toHaveAttribute('href', '/register?as=blogger');
    expect(screen.getByRole('link', { name: 'Зарегистрировать компанию' })).toHaveAttribute('href', '/register?as=company');

    const steps = screen.getByRole('region', { name: 'Как проходит сделка' });
    expect(within(steps).getAllByRole('listitem')).toHaveLength(4);

    const featured = await screen.findByRole('region', { name: 'Сейчас в каталоге' });
    expect(within(featured).getAllByRole('article').length).toBeGreaterThan(0);
    expect(screen.queryByText('Все сервисы работают')).not.toBeInTheDocument();
  });

  it('вошедшего сразу ведёт в кабинет, в шапке — название компании, а не почта', async () => {
    mockSignedIn('company@example.com');
    await startSession();
    const { router } = renderApp('/');

    await waitFor(() => expect(router.state.location.pathname).toBe('/company'));
    expect(await screen.findByRole('button', { name: 'Аккаунт: Компания' })).toBeInTheDocument();
    expect(screen.queryByText('company@example.com', { selector: '.appbar *' })).not.toBeInTheDocument();
    expect(screen.getByRole('navigation', { name: 'Разделы кабинета' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Выйти' })).toBeInTheDocument();
  });

  it('регистрация с главной уже знает роль', async () => {
    await startSession();
    renderApp('/register?as=company');
    expect(await screen.findByRole('radio', { name: /Компания/ })).toBeChecked();
  });
});
