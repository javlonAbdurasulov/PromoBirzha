import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { mockPayout } from '@/mocks/payments';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('выплаты в админке', () => {
  it('сотрудник видит реквизиты целиком и отмечает перевод номером поручения', async () => {
    const user = userEvent.setup();
    mockPayout(600_000);
    mockSignedIn('admin@example.com', 'mfa');
    await startSession();
    renderApp('/admin');

    expect(await screen.findByText('Сверка денег: всё сходится.')).toBeInTheDocument();
    expect(await screen.findByText('20208000905123454821')).toBeInTheDocument();
    expect(screen.getByText('600 000 сум')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Перевод сделан' }));
    const dialog = await screen.findByRole('dialog', { name: /^Перевод 600\s000\sсум сделан\?$/ });
    await user.click(within(dialog).getByRole('button', { name: 'Отметить перевод' }));
    expect(within(dialog).getByText('Номер платёжного поручения из банка.')).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText('Номер платёжного поручения'), 'ПП-1042');
    await user.click(within(dialog).getByRole('button', { name: 'Отметить перевод' }));

    expect(await screen.findByText('Выплат в очереди нет')).toBeInTheDocument();
  });
});
