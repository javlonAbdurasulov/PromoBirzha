import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('документы', () => {
  it('соглашение открывается гостю с редакцией, на которую дают согласие', async () => {
    const user = userEvent.setup();
    renderApp('/legal/terms');

    expect(await screen.findByRole('heading', { level: 1, name: 'Пользовательское соглашение' })).toBeInTheDocument();
    expect(await screen.findByText(/^Редакция от /)).toBeInTheDocument();
    expect(screen.getByText(/Черновик/)).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Обязанности блогера' })).toBeInTheDocument();
    expect(screen.getByText(/пометка «Реклама»/)).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'политика обработки персональных данных' }));
    expect(await screen.findByRole('heading', { level: 1, name: 'Политика обработки персональных данных' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Кому передаём' })).toBeInTheDocument();
  });

  it('в форме регистрации согласия ведут на тексты документов', async () => {
    await startSession();
    renderApp('/register');
    expect(await screen.findByRole('link', { name: 'пользовательское соглашение' })).toHaveAttribute('href', '/legal/terms');
    expect(screen.getByRole('link', { name: 'политике' })).toHaveAttribute('href', '/legal/privacy');
  });

  it('ссылки на документы есть в подвале каждой страницы', async () => {
    renderApp('/catalog');
    const footer = await screen.findByRole('navigation', { name: 'Документы' });
    expect(footer).toBeInTheDocument();
  });
});
