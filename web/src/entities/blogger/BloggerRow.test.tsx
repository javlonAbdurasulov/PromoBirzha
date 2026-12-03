import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { BloggerRow } from './BloggerRow';
import type { BloggerSummary } from './types';

const base: BloggerSummary = {
  id: 'b1',
  name: 'Дилноза Каримова',
  niche: 'Кафе и рецепты',
  subscribers: 48000,
  avgViews: 12400,
  verification: 'verified',
  rating: { value: 4.8, reviews: 31 },
  dealsCount: 27,
  price: { amount: '120000000', currency: 'UZS' },
  nearestFreeDate: '2026-12-09',
};

describe('BloggerRow', () => {
  it('показывает охват коротко и всегда с уровнем проверки', () => {
    render(<BloggerRow blogger={base} onChooseDate={() => {}} />);

    expect(screen.getByText(/≈\s12\sтыс\.\sпросмотров/)).toBeInTheDocument();
    expect(screen.getByText('проверено платформой')).toBeInTheDocument();
  });

  it('у рейтинга всегда есть число отзывов с правильным окончанием', () => {
    render(<BloggerRow blogger={{ ...base, rating: { value: 4.9, reviews: 64 } }} onChooseDate={() => {}} />);

    expect(screen.getByText('4,9')).toBeInTheDocument();
    expect(screen.getByText(/64 отзыва/)).toBeInTheDocument();
  });

  it('у новичка честно пишет, что сделок нет, а цифры — со слов блогера', () => {
    render(<BloggerRow blogger={{ ...base, rating: null, dealsCount: 0, verification: 'declared' }} onChooseDate={() => {}} />);

    expect(screen.getByText('Новый на платформе, 0 сделок')).toBeInTheDocument();
    expect(screen.getByText('со слов блогера')).toBeInTheDocument();
  });

  it('кнопка передаёт выбранного блогера', async () => {
    const onChooseDate = vi.fn();
    const user = userEvent.setup();
    render(<BloggerRow blogger={base} onChooseDate={onChooseDate} />);

    await user.click(screen.getByRole('button', { name: 'Выбрать дату' }));

    expect(onChooseDate).toHaveBeenCalledWith(base);
  });

  it('без свободных дат кнопка недоступна и это написано словами', () => {
    render(<BloggerRow blogger={{ ...base, nearestFreeDate: null }} onChooseDate={() => {}} />);

    expect(screen.getByText('нет свободных дат')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Выбрать дату' })).toBeDisabled();
  });
});
