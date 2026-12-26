import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { seedReadyFile } from '@/mocks/files';
import { MOCK_BLOGGER_ID, mockOrder } from '@/mocks/payments';
import { mockReport } from '@/mocks/reports';
import { startSession } from '@/shared/auth';
import { preloadPage, renderApp } from '@/test/renderApp';

preloadPage(() => import('./OrderPage'));

const hoursAgo = (hours: number) => new Date(Date.now() - hours * 3_600_000).toISOString();
const plain = (text: string | null) => (text ?? '').replace(/\s/g, ' ');

const published = (hours: number, patch = {}) =>
  mockOrder({ status: 'completed', publicationUrl: 'https://t.me/dilnoza_eats/118', publishedAt: hoursAgo(hours), closedAt: hoursAgo(1), ...patch });

async function open(orderId: string, email: string, path = '') {
  mockSignedIn(email);
  await startSession();
  return renderApp(`/orders/${orderId}${path}`);
}

describe('отчёт по рекламе', () => {
  it('блогер присылает просмотры со скриншотом, потом исправляет опечатку; скриншот остаётся', async () => {
    const user = userEvent.setup();
    const order = published(30);
    await open(order.id, 'blogger@example.com');
    const day = await screen.findByRole('region', { name: 'Через 24 часа' });
    // Недельной цифры ещё не ждём — только говорим когда.
    expect(within(screen.getByRole('region', { name: 'Через 7 дней' })).getByText(/^Можно будет прислать/)).toBeInTheDocument();

    await user.click(within(day).getByRole('button', { name: 'Отправить' }));
    expect(within(day).getByText('Впишите число со счётчика, например 12480.')).toBeInTheDocument();

    await user.type(within(day).getByLabelText('Сколько просмотров сейчас'), '12 480');
    await user.upload(within(day).getByLabelText('Выбрать скриншот'), new File(['png'], 'счётчик.png', { type: 'image/png' }));
    expect(await within(day).findByText(/Готово/)).toBeInTheDocument();
    await user.click(within(day).getByRole('button', { name: 'Отправить' }));

    await user.click(await within(day).findByRole('button', { name: 'Исправить' }));
    const field = within(day).getByLabelText('Сколько просмотров сейчас');
    expect(field).toHaveValue('12480');
    await user.clear(field);
    await user.type(field, '12840');
    await user.click(within(day).getByRole('button', { name: 'Сохранить' }));
    await waitFor(() => expect(plain(day.textContent)).toContain('12 840 просмотров'));
    expect(within(day).getByText(/^Со слов блогера, есть скриншот.*исправлено/)).toBeInTheDocument();
  });

  it('за неделю меньше, чем за сутки, — ошибка у поля', async () => {
    const user = userEvent.setup();
    const order = published(8 * 24);
    mockReport(order.id, 'day', 12_480);
    await open(order.id, 'blogger@example.com');
    const week = await screen.findByRole('region', { name: 'Через 7 дней' });
    await user.type(within(week).getByLabelText('Сколько просмотров сейчас'), '900');
    await user.click(within(week).getByRole('button', { name: 'Отправить' }));
    expect(await within(week).findByText(/не может быть меньше, чем за 24 часа/)).toBeInTheDocument();
  });

  it('заказчик видит цифру с источником, а не форму; открывает отчёт и сохраняет его в PDF', async () => {
    const user = userEvent.setup();
    const order = published(5 * 24);
    mockReport(order.id, 'day', 12_480);
    await open(order.id, 'company@example.com');
    const day = await screen.findByRole('region', { name: 'Через 24 часа' });
    expect(plain(day.textContent)).toContain('12 480 просмотров');
    expect(within(day).getByText(/^Со слов блогера, без скриншота/)).toBeInTheDocument();
    expect(screen.queryByLabelText('Сколько просмотров сейчас')).not.toBeInTheDocument();
    expect(screen.getByText(/платформа их не проверяет/)).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'Открыть отчёт' }));
    const sheet = await screen.findByRole('article', { name: 'Отчёт' });
    expect(plain(sheet.textContent)).toContain('12 480 просмотров');
    // Заголовок ставит эффект — сразу после появления отчёта, а не вместе с ним.
    await waitFor(() => expect(document.title).toContain(`@${order.handle}`));
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    await user.click(screen.getByRole('button', { name: 'Сохранить в PDF' }));
    expect(print).toHaveBeenCalledOnce();
  });

  it('пока скриншот не загрузился, PDF не сохраняем', async () => {
    const order = published(5 * 24);
    mockReport(order.id, 'day', 12_480, { fileIds: [seedReadyFile(MOCK_BLOGGER_ID, 'reportProof', 'счётчик.png', 'image/png')] });
    await open(order.id, 'company@example.com', '/report');
    const shot = await screen.findByRole('img', { name: 'Скриншот счётчика: счётчик.png' });
    const button = screen.getByRole('button', { name: /Готовим скриншоты/ });
    expect(button).toHaveAttribute('aria-busy', 'true');
    shot.dispatchEvent(new Event('load'));
    expect(await screen.findByRole('button', { name: 'Сохранить в PDF' })).toBeEnabled();
  });

  it('у сторис одна цифра; пропущенная не выдаётся за ноль', async () => {
    const order = published(5 * 24, { platform: 'instagram', format: 'story' });
    await open(order.id, 'company@example.com');
    const day = await screen.findByRole('region', { name: 'Через 24 часа' });
    expect(within(day).getByText('Блогер не прислал цифру.')).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Через 7 дней' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Открыть отчёт' })).not.toBeInTheDocument();
  });
});
