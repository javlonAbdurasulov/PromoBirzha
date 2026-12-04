import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { MemoryRouter } from 'react-router';
import { server } from '@/mocks/server';
import { ToastProvider } from '@/shared/ui';
import { SystemPage } from './SystemPage';

const renderPage = () =>
  render(
    <MemoryRouter>
      <ToastProvider>
        <SystemPage />
      </ToastProvider>
    </MemoryRouter>,
  );

const apiSection = () => within(screen.getByRole('region', { name: 'Подключение к API' }));

describe('SystemPage', () => {
  it('показывает загрузку, а затем состояние API', async () => {
    renderPage();

    expect(apiSection().getByLabelText('Проверяем API')).toBeInTheDocument();
    expect(await apiSection().findByText('Все сервисы работают')).toBeInTheDocument();
  });

  it('при ошибке показывает код для поддержки (traceId) и не раскрывает детали сервера', async () => {
    server.use(
      http.get('/health/ready', () =>
        HttpResponse.json(
          { title: 'NpgsqlException: password authentication failed', status: 500, traceId: 'b31f719da9fed0ed259bec3b44574f39' },
          { status: 500 },
        ),
      ),
    );

    renderPage();

    const alert = (await apiSection().findByText('Не удалось проверить API')).closest('[role="alert"]');
    expect(alert).not.toBeNull();
    expect(alert).toHaveTextContent('b31f719da9fed0ed259bec3b44574f39');
    expect(alert).not.toHaveTextContent('Npgsql');
  });

  it('отличает «нет сети» от ошибки сервера', async () => {
    server.use(http.get('/health/ready', () => HttpResponse.error()));

    renderPage();

    expect(await apiSection().findByText(/Нет связи с сервером/)).toBeInTheDocument();
  });

  it('кнопка «Попробовать ещё раз» повторяет запрос', async () => {
    server.use(http.get('/health/ready', () => HttpResponse.error(), { once: true }));
    const user = userEvent.setup();

    renderPage();
    await user.click(await apiSection().findByRole('button', { name: 'Попробовать ещё раз' }));

    expect(await apiSection().findByText('Все сервисы работают')).toBeInTheDocument();
  });

  it('показывает суммы в сумах из минимальных единиц', () => {
    renderPage();

    const money = within(screen.getByRole('region', { name: 'Деньги' }));
    expect(money.getByText(/^1\s000\sсум$/)).toBeInTheDocument();
  });

  it('кнопка отклика блокируется на время отправки и сообщает об успехе', async () => {
    const user = userEvent.setup();
    renderPage();

    const button = screen.getByRole('button', { name: /Откликнуться за 1\s200\s000\sсум/ });
    await user.click(button);

    expect(button).toBeDisabled();
    expect(await screen.findByText(/Отклик отправлен/, {}, { timeout: 3000 })).toBeInTheDocument();
  });

  it('выбор даты сразу подставляется в кнопку бронирования', async () => {
    const user = userEvent.setup();
    renderPage();

    const free = screen.getAllByRole('radio').filter((r) => !(r as HTMLInputElement).disabled);
    const target = free[free.length - 1];
    if (!target) throw new Error('Нет свободных дат в демо-неделе');
    await user.click(target);

    expect(screen.getByRole('button', { name: /^Забронировать на (понедельник|вторник|среду|четверг|пятницу|субботу|воскресенье), \d+ / })).toBeInTheDocument();
  });

  it('каталог показывает по одному блогеру на строку с уровнем проверки', () => {
    renderPage();

    const catalog = within(screen.getByRole('region', { name: 'Каталог' }));
    expect(catalog.getAllByRole('article')).toHaveLength(3);
    expect(catalog.getByText('подтверждено сделками')).toBeInTheDocument();
    expect(catalog.getByText('со слов блогера')).toBeInTheDocument();
  });

  it('необратимое действие просит подтверждения', async () => {
    const user = userEvent.setup();
    renderPage();

    const [cancelButton] = screen.getAllByRole('button', { name: 'Отменить отклик' });
    if (!cancelButton) throw new Error('Нет кнопки «Отменить отклик»');
    await user.click(cancelButton);

    expect(screen.getByRole('heading', { name: 'Отменить отклик на заказ?' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Оставить отклик' }));
    expect(screen.queryByRole('heading', { name: 'Отменить отклик на заказ?' })).not.toBeInTheDocument();
  });
});
