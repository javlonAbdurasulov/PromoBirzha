import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type {
  LedgerCheck,
  OperationsPage,
  PaymentMethod,
  Payout,
  PayoutRequisites,
  PayoutState,
  ReconciliationReport,
  StaffPayout,
  TopUp,
  Wallet,
} from '@/shared/api/types';
import { sumsToMinor } from '@/features/profile/money';

const CURRENCY = 'UZS';

/** Сумма из поля ввода в MoneyDto. Поле уже проверено формой, поэтому пустой результат — ошибка программы. */
export function moneyFromSums(sums: string) {
  const amount = sumsToMinor(sums);
  if (amount === null) throw new Error('Сумма не прошла проверку формы.');
  return { amount, currency: CURRENCY };
}

export const walletKeys = {
  all: ['wallet'] as const,
  wallet: ['wallet', 'summary'] as const,
  operations: (page: number) => ['wallet', 'operations', page] as const,
  topUp: (id: string) => ['wallet', 'top-up', id] as const,
  topUps: ['wallet', 'top-ups'] as const,
  payouts: ['wallet', 'payouts'] as const,
  staffPayouts: (status: PayoutState | 'all') => ['admin', 'payouts', status] as const,
  ledger: ['admin', 'ledger'] as const,
  reconciliation: ['admin', 'reconciliation'] as const,
};

export const paymentsApi = {
  wallet: async (): Promise<Wallet> => required((await api.GET('/api/wallet')).data),

  operations: async (page: number): Promise<OperationsPage> =>
    required((await api.GET('/api/wallet/operations', { params: { query: { page } } })).data),

  createTopUp: async (sums: string, method: PaymentMethod): Promise<TopUp> =>
    required((await api.POST('/api/wallet/top-ups', { body: { amount: moneyFromSums(sums), method } })).data),

  topUps: async (): Promise<TopUp[]> => required((await api.GET('/api/wallet/top-ups')).data),

  topUp: async (topUpId: string): Promise<TopUp> =>
    required((await api.GET('/api/wallet/top-ups/{topUpId}', { params: { path: { topUpId } } })).data),

  completeSandbox: async (topUpId: string): Promise<TopUp> =>
    required((await api.POST('/api/wallet/top-ups/{topUpId}/sandbox-complete', { params: { path: { topUpId } } })).data),

  requestPayout: async (requestId: string, sums: string, requisites: PayoutRequisites): Promise<Payout> =>
    required((await api.POST('/api/wallet/payouts', { body: { requestId, amount: moneyFromSums(sums), requisites } })).data),

  payouts: async (): Promise<Payout[]> => required((await api.GET('/api/wallet/payouts')).data),

  staffPayouts: async (status: PayoutState | 'all'): Promise<StaffPayout[]> =>
    required((await api.GET('/api/admin/payouts', { params: { query: status === 'all' ? {} : { status } } })).data),

  markPaid: async (payoutId: string, bankReference: string): Promise<void> => {
    await api.POST('/api/admin/payouts/{payoutId}/paid', { params: { path: { payoutId } }, body: { bankReference } });
  },

  rejectPayout: async (payoutId: string, reason: string): Promise<void> => {
    await api.POST('/api/admin/payouts/{payoutId}/reject', { params: { path: { payoutId } }, body: { reason } });
  },

  ledgerCheck: async (): Promise<LedgerCheck> => required((await api.GET('/api/admin/ledger/check')).data),

  reconciliationReports: async (): Promise<ReconciliationReport[]> =>
    required((await api.GET('/api/admin/payments/reconciliation')).data),

  runReconciliation: async (): Promise<ReconciliationReport> =>
    required((await api.POST('/api/admin/payments/reconciliation')).data),
};
