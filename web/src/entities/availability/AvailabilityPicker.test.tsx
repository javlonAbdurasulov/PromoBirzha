import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { AvailabilityPicker, type AvailabilityDay } from './AvailabilityPicker';

const DAYS: AvailabilityDay[] = [
  { date: '2026-12-07', status: 'booked' },
  { date: '2026-12-08', status: 'free' },
  { date: '2026-12-09', status: 'free' },
  { date: '2026-12-10', status: 'hot', discountPercent: 20, hotPrice: { amount: '96000000', currency: 'UZS' } },
];

function Harness() {
  const [value, setValue] = useState<string | null>('2026-12-08');
  return (
    <>
      <AvailabilityPicker days={DAYS} value={value} onChange={setValue} />
      <output>{value}</output>
    </>
  );
}

describe('AvailabilityPicker', () => {
  it('занятые дни недоступны для выбора', () => {
    render(<Harness />);

    expect(screen.getByRole('radio', { name: /7 дек\., занято/ })).toBeDisabled();
    expect(screen.getByRole('radio', { name: /9 дек\., свободно/ })).toBeEnabled();
  });

  it('выбранный день подписан «выбрано», клик меняет выбор', async () => {
    const user = userEvent.setup();
    render(<Harness />);

    expect(screen.getByRole('radio', { name: /8 дек\./ })).toBeChecked();
    expect(screen.getByText('выбрано')).toBeInTheDocument();

    await user.click(screen.getByRole('radio', { name: /9 дек\./ }));
    expect(screen.getByRole('radio', { name: /9 дек\./ })).toBeChecked();
    expect(screen.getByRole('status')).toHaveTextContent('2026-12-09');
  });

  it('у горящей даты видна цена со скидкой и пояснение', () => {
    render(<Harness />);

    expect(screen.getByText(/960\sтыс\./)).toBeInTheDocument();
    expect(screen.getByText(/10 дек\. — скидка 20%: блогер закрывает свободный день\./)).toBeInTheDocument();
  });
});
