import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { z } from 'zod';
import { describeError } from '@/features/auth/serverErrors';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { ApiError } from '@/shared/api/problem';
import type { Payout, PayoutState, Wallet } from '@/shared/api/types';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, FormAlert, TextField, useToast } from '@/shared/ui';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const STATE_LABEL: Record<PayoutState, string> = {
  requested: 'Ждёт перевода',
  paid: 'Отправлена',
  rejected: 'Отклонена — деньги на балансе',
};

const digitsOnly = (value: string) => value.replace(/\D/g, '');

/** Счёт по 4 цифры: «2020 8000 9051 2345 4821» — так его сверяют с выпиской. */
const groupAccount = (value: string) => digitsOnly(value).slice(0, 20).replace(/(\d{4})(?=\d)/g, '$1 ');

const makeSchema = (minMinor: string, availableMinor: string) =>
  z.object({
    amount: z
      .string()
      .refine((v) => sumsToMinor(v) !== null, { error: 'Целое число сумов.' })
      .refine((v) => BigInt(sumsToMinor(v) ?? '0') >= BigInt(minMinor), { error: `Не меньше ${groupDigits(minorToSums(minMinor))} сум.` })
      .refine((v) => BigInt(sumsToMinor(v) ?? '0') <= BigInt(availableMinor), { error: 'Больше, чем доступно на балансе.' }),
    recipient: z.string().trim().min(3, { error: 'ФИО или название — как в банке.' }).max(120),
    bankName: z.string().trim().min(2, { error: 'Например: Kapitalbank.' }).max(100),
    mfo: z.string().refine((v) => /^\d{5}$/.test(digitsOnly(v)), { error: 'МФО — 5 цифр.' }),
    accountNumber: z.string().refine((v) => /^\d{20}$/.test(digitsOnly(v)), { error: 'Расчётный счёт — 20 цифр.' }),
  });

type Form = z.infer<ReturnType<typeof makeSchema>>;

/** Поле ответа сервера → поле формы: реквизиты приходят как requisites.mfo. */
const SERVER_FIELDS: Record<string, keyof Form> = {
  amount: 'amount',
  'requisites.recipient': 'recipient',
  'requisites.bankName': 'bankName',
  'requisites.mfo': 'mfo',
  'requisites.accountNumber': 'accountNumber',
};

/** Вывод заработка на банковский счёт. Сотрудник делает перевод вручную, обычно в течение банковского дня. */
export function PayoutSection({ wallet }: { wallet: Wallet }) {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [requestId, setRequestId] = useState(() => crypto.randomUUID());
  const [formError, setFormError] = useState<string | null>(null);
  const payouts = useQuery({ queryKey: walletKeys.payouts, queryFn: paymentsApi.payouts });
  const canWithdraw = BigInt(wallet.available.amount) >= BigInt(wallet.minPayout.amount);

  const {
    register,
    handleSubmit,
    setError,
    setValue,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<Form>({
    resolver: zodResolver(makeSchema(wallet.minPayout.amount, wallet.available.amount)),
    defaultValues: { amount: '', recipient: '', bankName: '', mfo: '', accountNumber: '' },
  });

  const request = useMutation({
    mutationFn: (form: Form) =>
      paymentsApi.requestPayout(requestId, form.amount, {
        recipient: form.recipient.trim(),
        bankName: form.bankName.trim(),
        mfo: digitsOnly(form.mfo),
        accountNumber: digitsOnly(form.accountNumber),
      }),
  });

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      await request.mutateAsync(form);
      toast.show('Заявка на выплату принята. Деньги придут обычно в течение банковского дня.', 'success');
      reset();
      setRequestId(crypto.randomUUID());
      await queryClient.invalidateQueries({ queryKey: walletKeys.all });
    } catch (error) {
      if (!(error instanceof ApiError)) {
        setFormError(describeError(error));
        return;
      }

      const unmapped: string[] = [];
      for (const [field, messages] of Object.entries(error.fieldErrors)) {
        const target = SERVER_FIELDS[field];
        if (target) setError(target, { type: 'server', message: messages.join(' ') });
        else unmapped.push(messages.join(' '));
      }
      if (unmapped.length > 0 || Object.keys(error.fieldErrors).length === 0) {
        setFormError(unmapped.join(' ') || describeError(error));
      }
    }
  });

  const amountField = register('amount');
  const accountField = register('accountNumber');

  return (
    <Card className="wallet__section" aria-labelledby="payout-title">
      <h2 id="payout-title">Вывести на счёт</h2>
      {!canWithdraw ? (
        <p className="wallet__text">
          Вывести можно от {formatMoney(wallet.minPayout)}. Деньги появятся на балансе, когда заказчик подтвердит пост.
        </p>
      ) : (
        <form className="wallet__form" onSubmit={onSubmit} noValidate>
          <p className="wallet__text">
            Переводим на расчётный счёт в банке Узбекистана. Номер карты не подойдёт: мы его не храним.
          </p>
          {formError && <FormAlert>{formError}</FormAlert>}
          <TextField
            label="Сумма, сум"
            inputMode="numeric"
            hint={`Доступно ${formatMoney(wallet.available)}`}
            error={errors.amount?.message}
            {...amountField}
            onChange={(event) => setValue('amount', groupDigits(event.target.value), { shouldValidate: Boolean(errors.amount) })}
          />
          <div className="wallet__grid">
            <TextField label="Получатель" autoComplete="name" error={errors.recipient?.message} {...register('recipient')} />
            <TextField label="Банк" error={errors.bankName?.message} {...register('bankName')} />
            <TextField label="МФО банка" inputMode="numeric" maxLength={5} error={errors.mfo?.message} {...register('mfo')} />
            <TextField
              label="Расчётный счёт"
              inputMode="numeric"
              error={errors.accountNumber?.message}
              {...accountField}
              onChange={(event) =>
                setValue('accountNumber', groupAccount(event.target.value), { shouldValidate: Boolean(errors.accountNumber) })
              }
            />
          </div>
          <div>
            <Button type="submit" loading={isSubmitting} loadingLabel="Отправляем">
              Заказать выплату
            </Button>
          </div>
        </form>
      )}

      {payouts.data && payouts.data.length > 0 && <PayoutList payouts={payouts.data} />}
    </Card>
  );
}

const day = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', timeZone: PLATFORM_TIME_ZONE });

function PayoutList({ payouts }: { payouts: Payout[] }) {
  return (
    <div className="payouts">
      <h3>Выплаты</h3>
      <ul>
        {payouts.map((payout) => (
          <li key={payout.id} className={`payout payout--${payout.status}`}>
            <div>
              <strong>{formatMoney(payout.amount)}</strong>
              <span>
                {payout.requisites}, {day.format(new Date(payout.createdAt))}
              </span>
              {payout.rejectReason && <span>Причина: {payout.rejectReason}</span>}
            </div>
            <span className="payout__state">{STATE_LABEL[payout.status]}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
