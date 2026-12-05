import { mockOrder } from '@/mocks/payments';
import { chatClosedReason } from './chatRules';

describe('кто может писать в переписку', () => {
  const day = 86_400_000;

  it('стороны пишут, пока заказ открыт и ещё 30 дней после закрытия', () => {
    const now = Date.parse('2026-12-05T10:00:00Z');
    expect(chatClosedReason(mockOrder(), 'company', now)).toBeNull();
    const closed = mockOrder({ status: 'completed', closedAt: new Date(now - 29 * day).toISOString() });
    expect(chatClosedReason(closed, 'blogger', now)).toBeNull();
    const old = mockOrder({ status: 'completed', closedAt: new Date(now - 31 * day).toISOString() });
    expect(chatClosedReason(old, 'blogger', now)).toMatch(/только для чтения/);
  });

  it('модератор пишет только во время спора', () => {
    expect(chatClosedReason(mockOrder({ status: 'published' }), 'staff')).toMatch(/только во время спора/);
    expect(chatClosedReason(mockOrder({ status: 'disputed' }), 'staff')).toBeNull();
  });
});
