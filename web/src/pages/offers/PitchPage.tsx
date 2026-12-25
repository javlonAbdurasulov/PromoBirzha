import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { offerDay } from '@/features/offers/offerText';
import { pitchesApi, pitchKeys } from '@/features/offers/pitchesApi';
import { dayOptions, pitchDay, pitchStatus, pitchWhere } from '@/features/offers/pitchText';
import { useOpenDays } from '@/features/offers/useOpenDays';
import { formatMoment } from '@/features/orders/orderText';
import { orderKeys } from '@/features/orders/ordersApi';
import { moneyFromSums, walletKeys } from '@/features/payments/paymentsApi';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { keepText } from '@/features/profile/stats';
import { TrustLine } from '@/features/reviews/TrustLine';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { Pitch } from '@/shared/api/types';
import { formatWeekdayDayMonth } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { BackLink, Button, Card, EmptyState, ErrorState, FormAlert, Modal, Select, Skeleton, TextArea, TextField, useBackState } from '@/shared/ui';
import '../orders/orders.css';
import '../tasks/tasks.css';
import './offers.css';

const roundOf = (pitch: Pitch) => toNumber(pitch.round) ?? 1;

/** Предложение блогера с ценой: условия, чей ответ, ход торга; договорились — ссылка на заказ (ADR 0040). */
export function PitchPage() {
  const { pitchId = '' } = useParams();
  const back = useBackState('Предложение');
  const pitch = useQuery({
    queryKey: pitchKeys.one(pitchId),
    queryFn: () => pitchesApi.get(pitchId),
    retry: (count, error) => !(error instanceof ApiError && error.status === 404) && count < 2,
  });

  if (pitch.isPending) {
    return (
      <div className="page order" aria-busy="true">
        <Skeleton height={60} />
        <Skeleton height={240} />
      </div>
    );
  }

  if (pitch.isError) {
    return (
      <div className="page order">
        <BackLink to="/offers" label="Предложения" />
        {pitch.error instanceof ApiError && pitch.error.status === 404 ? (
          <EmptyState title="Предложение не найдено" description="Оно создано в другом аккаунте или ссылка с ошибкой." />
        ) : (
          <ErrorState
            error={pitch.error instanceof ApiError ? pitch.error : new ApiError('unexpected', 'Не удалось загрузить предложение.')}
            onRetry={() => void pitch.refetch()}
          />
        )}
      </div>
    );
  }

  const data = pitch.data;
  const status = pitchStatus(data);
  const blogger = data.viewerSide === 'blogger';
  const keep = toNumber(data.keepDays);
  return (
    <div className="page order">
      <BackLink to="/offers" label="Предложения" />
      <header className="order__head">
        <h1 className="page__title task__title">{data.title}</h1>
        <span className={`order-status order-status--${status.tone}`}>{status.label}</span>
      </header>
      <div className="order__layout">
        <div className="order__main">
          <Card className="order__section" aria-labelledby="pitch-text">
            <h2 id="pitch-text">{data.offerId ? 'Что предлагает компания' : 'Что предлагает блогер'}</h2>
            <p className="order__brief task__brief">{data.text}</p>
          </Card>
          {/* Сменились условия — форма и окно начинаются заново, со свежей ценой. */}
          <PitchStep key={roundOf(data)} pitch={data} />
          {data.history.length > 1 && <History pitch={data} />}
        </div>
        <Card className="order__terms" aria-label="Условия">
          <Term label={data.state === 'open' ? 'Цена сейчас' : 'Цена'}>{formatMoney(data.price)}</Term>
          <Term label="День выхода">{pitchDay(data.publishOn)}</Term>
          <Term label="Где">
            {pitchWhere(data)}
            <span className="order__muted">
              <br />@{data.handle}
            </span>
          </Term>
          {keep !== null && <Term label="Срок размещения">{keepText(keep)}</Term>}
          {blogger ? (
            <Term label="Компания">
              <Link to={`/companies/${data.company.profileId}`} state={back}>
                {data.company.name}
              </Link>
              <span className="order__muted">
                <br />
                <TrustLine trust={data.company.trust} newcomer="Новая на платформе" />
              </span>
            </Term>
          ) : (
            <Term label="Блогер">
              <Link to={`/bloggers/${data.blogger.profileId}`} state={back}>
                @{data.handle}
              </Link>
              <span className="order__muted">
                <br />
                {data.blogger.niche}
              </span>
            </Term>
          )}
          {data.offerId && (
            <Term label="Началось с">
              <Link to={`/offers/${data.offerId}`} state={back}>
                Предложения компании
              </Link>
            </Term>
          )}
          {data.state === 'open' && <Term label="Ответ до">{formatMoment(data.respondBy)}</Term>}
        </Card>
      </div>
    </div>
  );
}

function Term({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="term">
      <span className="term__label">{label}</span>
      <span className="term__value">{children}</span>
    </div>
  );
}

function PitchStep({ pitch }: { pitch: Pitch }) {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const [mode, setMode] = useState<'accept' | 'counter' | 'decline' | null>(null);
  const [reason, setReason] = useState('');
  const blogger = pitch.viewerSide === 'blogger';
  const other = blogger ? pitch.company.name : `@${pitch.handle}`;

  const accept = useMutation({
    mutationFn: () => pitchesApi.accept(pitch.id, roundOf(pitch)),
    onSuccess: async (order) => {
      queryClient.setQueryData(orderKeys.one(order.id), order);
      void queryClient.invalidateQueries({ queryKey: pitchKeys.all });
      void queryClient.invalidateQueries({ queryKey: walletKeys.all });
      void queryClient.invalidateQueries({ queryKey: orderKeys.list });
      await navigate(`/orders/${order.id}`);
    },
  });
  const decline = useMutation({
    mutationFn: () => pitchesApi.decline(pitch.id, reason.trim() || null),
    onSuccess: (next) => {
      setMode(null);
      queryClient.setQueryData(pitchKeys.one(next.id), next);
      void queryClient.invalidateQueries({ queryKey: pitchKeys.list });
    },
  });
  const cancel = () => {
    accept.reset();
    decline.reset();
    setMode(null);
  };

  if (pitch.state !== 'open') {
    if (pitch.state === 'accepted' && pitch.orderId) {
      return (
        <Card className="order__step order__step--done">
          <h2>Договорились</h2>
          <p>Дальше всё в заказе: телефон, переписка и оплата.</p>
          <div>
            <Link className="btn btn--primary" to={`/orders/${pitch.orderId}`}>
              <span className="btn__label">Открыть заказ</span>
            </Link>
          </div>
        </Card>
      );
    }
    return (
      <Card className="order__step order__step--closed">
        <h2>Не договорились</h2>
        <p>{pitch.state === 'expired' ? 'Срок ответа вышел.' : pitch.closedBy === pitch.viewerSide ? 'Вы отказались.' : `${other}: отказ.`}</p>
        {pitch.declineReason && <p>Причина: {pitch.declineReason}</p>}
      </Card>
    );
  }

  const declineDialog = mode === 'decline' && (
    <Modal
      open
      title="Отказаться?"
      onClose={cancel}
      actions={
        <>
          <Button variant="secondary" onClick={cancel}>
            Не сейчас
          </Button>
          <Button loading={decline.isPending} loadingLabel="Сохраняем" onClick={() => decline.mutate()}>
            Отказаться
          </Button>
        </>
      }
    >
      <p>Предложение закроется, названные условия перестанут действовать.{blogger && ' Новое этой компании можно отправить через 30 дней после этого.'}</p>
      <TextArea label="Причина" hint={`Необязательно, её увидит ${blogger ? 'компания' : 'блогер'}`} rows={2} maxLength={300} value={reason} onChange={(event) => setReason(event.target.value)} />
      {decline.isError && <FormAlert>{describeError(decline.error)}</FormAlert>}
    </Modal>
  );

  // Без дня или с занятым днём заказа не будет: вместо «Согласиться» — выбор дня.
  const stuck = !pitch.publishOn ? 'День выхода ещё не выбран.' : pitch.dayTaken ? `День ${formatWeekdayDayMonth(pitch.publishOn)} уже занят.` : null;

  if (!pitch.myTurn) {
    return (
      <Card className="order__step">
        <h2>Ждём ответа: {other}</h2>
        <p>
          {stuck
            ? `${stuck} Ждём, какой день назовёт другая сторона.`
            : blogger
              ? 'Держите этот день свободным. Если компания согласится, заказ появится сразу.'
              : `Если блогер согласится, ${formatMoney(pitch.price)} сразу заморозятся на вашем балансе.`}
        </p>
        <div>
          <Button variant="secondary" onClick={() => setMode('decline')}>
            Отказаться
          </Button>
        </div>
        {declineDialog}
      </Card>
    );
  }

  if (mode === 'counter') return <CounterForm pitch={pitch} onDone={() => setMode(null)} />;

  const last = pitch.history.at(-1);
  return (
    <Card className="order__step">
      <h2>
        {other} предлагает: {formatMoney(pitch.price)}
      </h2>
      <p>
        {stuck
          ? `${stuck} Выберите день — ${other} его подтвердит, и появится заказ. Цену можно оставить эту или назвать свою.`
          : `День выхода: ${pitchDay(pitch.publishOn)}. Можно согласиться или назвать свои цену и день.`}
      </p>
      {last?.message && <p className="order__brief">«{last.message}»</p>}
      <div className="order__actions">
        {stuck ? (
          <Button onClick={() => setMode('counter')}>Выбрать день</Button>
        ) : (
          <>
            <Button onClick={() => setMode('accept')}>Согласиться</Button>
            <Button variant="secondary" onClick={() => setMode('counter')}>
              Назвать свои условия
            </Button>
          </>
        )}
        <Button variant="ghost" onClick={() => setMode('decline')}>
          Отказаться
        </Button>
      </div>
      {declineDialog}
      {mode === 'accept' && (
        <Modal
          open
          title="Согласиться на эти условия?"
          onClose={cancel}
          actions={
            <>
              <Button variant="secondary" onClick={cancel}>
                Не сейчас
              </Button>
              <Button loading={accept.isPending} loadingLabel="Создаём заказ" onClick={() => accept.mutate()}>
                Согласиться
              </Button>
            </>
          }
        >
          <p>
            <strong>{formatMoney(pitch.price)}</strong>, {pitchDay(pitch.publishOn)}, {pitchWhere(pitch)} @{pitch.handle}.
          </p>
          <p>
            {blogger
              ? 'Заказ появится сразу. Деньги компании заморозятся на платформе и придут вам после выхода рекламы. Если на её балансе не хватит, она должна оплатить за 24 часа.'
              : 'Заказ появится сразу, а деньги заморозятся на вашем балансе до выхода рекламы. Не хватит — будет 24 часа, чтобы пополнить баланс и оплатить.'}
          </p>
          {accept.error && (
            <FormAlert>
              <span>{describeError(accept.error)}</span>
              {accept.error instanceof ApiError && accept.error.code === 'order.company_phone_required' && <Link to="/company">Заполнить профиль компании</Link>}
            </FormAlert>
          )}
        </Modal>
      )}
    </Card>
  );
}

function CounterForm({ pitch, onDone }: { pitch: Pitch; onDone: () => void }) {
  const queryClient = useQueryClient();
  const blogger = pitch.viewerSide === 'blogger';
  const { days, isPending, error: daysError } = useOpenDays(pitch.blogger.profileId, pitch.channelId, pitch.format);
  const [price, setPrice] = useState(groupDigits(minorToSums(pitch.price.amount)));
  const [day, setDay] = useState(pitch.publishOn ?? '');
  const [message, setMessage] = useState('');
  const [errors, setErrors] = useState<{ price?: string }>({});
  const chosenDay = days.includes(day) ? day : '';

  const send = useMutation({
    mutationFn: () => pitchesApi.counter(pitch.id, { round: roundOf(pitch), price: moneyFromSums(price), publishOn: chosenDay || null, message: message.trim() || null }),
    onSuccess: (next) => {
      queryClient.setQueryData(pitchKeys.one(next.id), next);
      void queryClient.invalidateQueries({ queryKey: pitchKeys.list });
      onDone();
    },
  });

  const submit = (event: FormEvent) => {
    event.preventDefault();
    const next: typeof errors = {};
    const minor = sumsToMinor(price);
    if (minor === null) next.price = 'Укажите цену в сумах.';
    else if (minor === pitch.price.amount && chosenDay === (pitch.publishOn ?? '')) next.price = pitch.publishOn ? 'Это те же условия. Измените цену или день либо согласитесь.' : 'Это та же цена. Выберите день или измените цену.';
    setErrors(next);
    if (Object.keys(next).length === 0) send.mutate();
  };

  const server = send.error instanceof ApiError ? send.error.fieldErrors : {};
  const known = Boolean(server['price'] ?? server['publishOn'] ?? server['message']);

  return (
    <Card className="order__step" aria-labelledby="counter-title">
      <h2 id="counter-title">Ваши условия</h2>
      <p>
        {blogger
          ? 'Если компания согласится, заказ появится сразу: держите этот день свободным.'
          : 'Если блогер согласится, эта сумма сразу заморозится на вашем балансе. Пока он не ответил, можно отказаться.'}
      </p>
      {isPending ? (
        <Skeleton height={180} />
      ) : (
        <form className="reply-form" onSubmit={submit} noValidate>
          <div className="task-form__grid">
            <TextField label="Цена, сум" inputMode="numeric" value={price} error={errors.price ?? server['price']?.[0]} onChange={(event) => setPrice(groupDigits(event.target.value))} />
            <Select
              label="День выхода"
              hint={days.length === 0 ? 'Свободных дней сейчас нет — можно договориться о цене, а день выбрать позже' : blogger ? 'Ваши свободные даты' : 'Свободные даты блогера'}
              value={chosenDay}
              error={server['publishOn']?.[0]}
              options={dayOptions(days)}
              onChange={(event) => setDay(event.target.value)}
            />
          </div>
          {daysError && <FormAlert>{describeError(daysError)}</FormAlert>}
          {!chosenDay && <p className="order__muted">Заказ появится, когда вы вместе выберете день.</p>}
          <TextArea label="Сообщение" hint="Необязательно" rows={2} maxLength={300} value={message} error={server['message']?.[0]} onChange={(event) => setMessage(event.target.value)} />
          {send.error && !known && (
            <FormAlert>
              <span>{describeError(send.error)}</span>
              {send.error instanceof ApiError && send.error.code === 'order.company_phone_required' && <Link to="/company">Заполнить профиль компании</Link>}
            </FormAlert>
          )}
          <div className="order__actions">
            <Button type="submit" loading={send.isPending} loadingLabel="Отправляем">
              Предложить
            </Button>
            <Button variant="secondary" onClick={onDone}>
              Назад к условиям
            </Button>
          </div>
        </form>
      )}
    </Card>
  );
}

/** Весь торг по порядку: кто какую цену и день называл. */
function History({ pitch }: { pitch: Pitch }) {
  return (
    <Card className="order__section" aria-labelledby="pitch-history">
      <h2 id="pitch-history">Как договаривались</h2>
      <ol className="pitch-history" aria-labelledby="pitch-history">
        {pitch.history.map((terms) => (
          <li key={toNumber(terms.round)}>
            <span className="pitch-history__who">{terms.side === pitch.viewerSide ? 'Вы' : terms.side === 'company' ? pitch.company.name : `@${pitch.handle}`}</span>
            <strong>{formatMoney(terms.price)}</strong>
            <span>{terms.publishOn ? formatWeekdayDayMonth(terms.publishOn) : 'день — позже'}</span>
            <span className="order__muted">{offerDay(terms.createdAt)}</span>
            {terms.message && <p>{terms.message}</p>}
          </li>
        ))}
      </ol>
    </Card>
  );
}
