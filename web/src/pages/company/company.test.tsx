import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { server } from '@/mocks/server';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('кабинет компании', () => {
  it('создание профиля: бюджет уходит в минимальных единицах', async () => {
    const user = userEvent.setup();
    let sent: Record<string, unknown> | null = null;
    server.events.on('request:start', async ({ request }) => {
      if (request.method === 'PUT' && request.url.endsWith('/api/company/profile')) sent = (await request.clone().json()) as Record<string, unknown>;
    });
    mockSignedIn('company@example.com');
    await startSession();
    renderApp('/company');

    await screen.findByRole('heading', { name: 'Профиль компании' });
    await user.type(await screen.findByLabelText('Название'), 'Kofe Lab');
    await user.type(screen.getByLabelText('Сфера'), 'Кофейни');
    await user.type(screen.getByLabelText('Обычный бюджет на одну интеграцию, сум'), '3000000');
    expect(screen.getByLabelText('Обычный бюджет на одну интеграцию, сум')).toHaveValue('3 000 000');
    await user.click(screen.getByRole('button', { name: 'Создать профиль' }));

    expect(await screen.findByRole('heading', { name: 'Kofe Lab' })).toBeInTheDocument();
    expect(sent).toMatchObject({ name: 'Kofe Lab', typicalBudget: { amount: '300000000', currency: 'UZS' }, website: null, version: null });
    server.events.removeAllListeners();
  });

  it('логотип: загружается после создания профиля', async () => {
    const user = userEvent.setup();
    mockSignedIn('company@example.com');
    await startSession();
    renderApp('/company');

    await user.type(await screen.findByLabelText('Название'), 'Kofe Lab');
    await user.type(screen.getByLabelText('Сфера'), 'Кофейни');
    await user.click(screen.getByRole('button', { name: 'Создать профиль' }));
    expect(await screen.findByRole('heading', { name: 'Логотип' })).toBeInTheDocument();

    await user.upload(screen.getByLabelText('Логотип компании: выбрать файл'), new File([new Uint8Array(512)], 'logo.webp', { type: 'image/webp' }));
    expect(await screen.findByText('Логотип обновлён.', undefined, { timeout: 4000 })).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Логотип компании: текущая' })).toHaveAttribute('src', expect.stringMatching(/\/content$/));
  });
});
