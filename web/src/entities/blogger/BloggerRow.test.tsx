import { render, screen } from '@testing-library/react';
import { BloggerRow } from './BloggerRow';
import type { BloggerSummary } from './types';

const base: BloggerSummary = {
  id: 'b1',
  name: 'Дилноза Каримова',
  niche: 'Кафе и рецепты',
  city: 'Ташкент',
  subscribers: 48000,
  avgViews: 12400,
  statsPeriodDays: 30,
  verification: 'verified',
  ownershipVerified: true,
  rating: { value: 4.8, reviews: 31 },
  dealsCount: 27,
  price: { amount: '120000000', currency: 'UZS' },
  priceTerms: 'закреп 24 ч, не удалять 7 дней',
  nearestFreeDate: '2026-12-09',
};

const action = <a href="/bloggers/b1">Открыть профиль</a>;

describe('BloggerRow', () => {
  it('показывает охват коротко и всегда с уровнем проверки', () => {
    render(<BloggerRow blogger={base} action={action} />);

    expect(screen.getByText(/≈\s12\sтыс\.\sпросмотров/)).toBeInTheDocument();
    expect(screen.getByText('проверено платформой')).toBeInTheDocument();
  });

  it('у рейтинга всегда есть число отзывов с правильным окончанием', () => {
    render(<BloggerRow blogger={{ ...base, rating: { value: 4.9, reviews: 64 } }} action={action} />);

    expect(screen.getByText('4,9')).toBeInTheDocument();
    expect(screen.getByText(/64 отзыва/)).toBeInTheDocument();
  });

  it('у новичка честно пишет, что сделок нет, а цифры — со слов блогера', () => {
    render(<BloggerRow blogger={{ ...base, rating: null, dealsCount: 0, verification: 'declared' }} action={action} />);

    expect(screen.getByText('Новый на платформе, 0 сделок')).toBeInTheDocument();
    expect(screen.getByText('со слов блогера')).toBeInTheDocument();
  });

  it('подтверждённый аккаунт отмечен и для скринридера', () => {
    render(<BloggerRow blogger={base} action={action} />);

    expect(screen.getByRole('heading', { name: 'Дилноза Каримова, аккаунт подтверждён' })).toBeInTheDocument();
  });

  it('другой период просмотров пишет рядом с цифрой, а без просмотров — словами', () => {
    const { rerender } = render(<BloggerRow blogger={{ ...base, statsPeriodDays: 7 }} action={action} />);
    expect(screen.getByText(/за 7 дней/)).toBeInTheDocument();

    rerender(<BloggerRow blogger={{ ...base, avgViews: null }} action={action} />);
    expect(screen.getByText('Просмотры не указаны')).toBeInTheDocument();
    expect(screen.queryByText('проверено платформой')).not.toBeInTheDocument();
  });

  it('цена с условиями и ближайшая дата; без дат — словами', () => {
    const { rerender } = render(<BloggerRow blogger={base} action={action} />);
    expect(screen.getByText('закреп 24 ч, не удалять 7 дней')).toBeInTheDocument();
    expect(screen.getByText(/свободно с 9 дек/)).toBeInTheDocument();

    rerender(<BloggerRow blogger={{ ...base, nearestFreeDate: null }} action={action} />);
    expect(screen.getByText('нет свободных дат')).toBeInTheDocument();
  });
});
