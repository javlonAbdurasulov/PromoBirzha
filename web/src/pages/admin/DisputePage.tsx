import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ExternalLink } from 'lucide-react';
import { useId, useState, type FormEvent, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { refreshOrder } from '@/features/orders/orderLive';
import { disputeKeys, disputesApi } from '@/features/orders/ordersApi';
import { onlinePart, STATUS_LABEL } from '@/features/orders/orderText';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { ApiError } from '@/shared/api/problem';
import type { DisputeDecision, Order } from '@/shared/api/types';
import { formatWeekdayDayMonth } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { BackLink, Button, Card, EmptyState, ErrorState, FormAlert, Modal, Skeleton, TextArea, useBackState, useToast } from '@/shared/ui';
import { OrderChat } from '../orders/OrderChat';
import '../orders/orders.css';
import './moderation.css';

const COMMENT_MIN = 10;
const COMMENT_MAX = 1000;

/** Разбор спора модератором: условия, пост, переписка и решение с комментарием для обеих сторон. */
export function DisputePage() {
  const back = useBackState('Спор');
  const { orderId = '' } = useParams();
  const order = useQuery({
    queryKey: disputeKeys.one(orderId),
    queryFn: () => disputesApi.get(orderId),
    retry: (count, error) => !(error instanceof ApiError && (error.status === 404 || error.status === 403)) && count < 2,
  });

  if (order.isPending) {
    return (
      <div className="page order">
        <Skeleton height={60} />
        <Skeleton height={240} />
      </div>
    );
  }

  if (order.isError) {
    const status = order.error instanceof ApiError ? order.error.status : 0;
    return (
      <div className="page order">
        <BackLink to="/admin" label="Модерация" />
        {status === 404 ? (
          <EmptyState title="Заказ не найден" description="Проверьте ссылку или вернитесь к очереди споров." />
        ) : status === 403 ? (
          <EmptyState title="Нужен вход с кодом из приложения" description="Споры разбирают только сотрудники, вошедшие со вторым фактором." />
        ) : (
          <ErrorState
            error={order.error instanceof ApiError ? order.error : new ApiError('unexpected', 'Не удалось загрузить заказ.')}
            onRetry={() => void order.refetch()}
          />
        )}
      </div>
    );
  }

  const data = order.data;
  return (
    <div className="page order">
      <BackLink to="/admin" label="Модерация" />
      <header className="order__head">
        <h1 className="page__title">Спор: {data.companyName} — {data.bloggerName}</h1>
        <span className={`order-status order-status--${data.status === 'disputed' ? 'waiting' : 'closed'}`}>{STATUS_LABEL[data.status]}</span>
      </header>

      <div className="order__layout">
        <div className="order__main">
          {data.status === 'disputed' ? (
            <ResolveForm order={data} />
          ) : (
            <Card className="order__step order__step--done" aria-label="Решение">
              <h2>Спор решён</h2>
              {data.resolution && <p>{data.resolution}</p>}
            </Card>
          )}
          <Card className="order__section">
            <h2>Причина компании</h2>
            <p className="order__brief">{data.disputeReason}</p>
          </Card>
          <Card className="order__section">
            <h2>Задача блогеру</h2>
            <p className="order__brief">{data.brief}</p>
          </Card>
          {data.publicationUrl && (
            <Card className="order__section">
              <h2>Публикация</h2>
              <a className="order__link" href={data.publicationUrl} target="_blank" rel="noopener noreferrer">
                {data.publicationUrl}
                <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
                <span className="visually-hidden"> (откроется в новой вкладке)</span>
              </a>
            </Card>
          )}
          <OrderChat order={data} viewer="staff" />
        </div>

        <Card className="order__terms" aria-label="Условия">
          <Term label="Компания">{data.companyName}</Term>
          <Term label="Блогер">
            <Link to={`/bloggers/${data.bloggerProfileId}`} state={back}>{data.bloggerName}</Link>
          </Term>
          <Term label="Площадка">
            <a href={data.channelUrl} target="_blank" rel="noopener noreferrer">
              {PLATFORM_LABEL[data.platform]} @{data.handle}
            </a>
          </Term>
          <Term label="Формат">{formatLabel(data.platform, data.format)}</Term>
          <Term label="День выхода">{formatWeekdayDayMonth(data.publishOn)}</Term>
          <Term label="Цена">{formatMoney(data.price)}</Term>
          {(data.addons ?? [])
            .filter((addon) => addon.state === 'accepted')
            .map((addon) => (
              <Term key={addon.id} label="Из них доп">
                {addon.text}: {formatMoney(addon.price)}
              </Term>
            ))}
          {data.cashPart && (
            <>
              <Term label="Через сайт (в споре)">{formatMoney(onlinePart(data))}</Term>
              <Term label="Наличными">
                {formatMoney(data.cashPart)}
                <span className="order__muted"> — вне платформы, решением не распределяется</span>
              </Term>
            </>
          )}
          <Term label="Блогеру на баланс">{formatMoney(data.bloggerPayout)}</Term>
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

function ResolveForm({ order }: { order: Order }) {
  const queryClient = useQueryClient();
  const toast = useToast();
  const navigate = useNavigate();
  const name = useId();
  const [decision, setDecision] = useState<DisputeDecision | null>(null);
  const [comment, setComment] = useState('');
  const [errors, setErrors] = useState<{ decision?: string; comment?: string }>({});
  const [confirming, setConfirming] = useState(false);
  const resolve = useMutation({
    mutationFn: () => disputesApi.resolve(order.id, decision ?? 'blogger', comment.trim()),
    onSuccess: async () => {
      await refreshOrder(queryClient, order.id);
      toast.show('Спор решён, стороны получили решение.', 'success');
      void navigate('/admin');
    },
  });

  const submit = (event: FormEvent) => {
    event.preventDefault();
    const next: typeof errors = {};
    if (!decision) next.decision = 'Выберите, кому уходят деньги.';
    if (comment.trim().length < COMMENT_MIN) next.comment = 'Объясните решение обеим сторонам: от 10 символов.';
    setErrors(next);
    if (Object.keys(next).length === 0) setConfirming(true);
  };

  const outcome =
    decision === 'company'
      ? `Компании вернутся ${formatMoney(onlinePart(order))}.`
      : `Блогеру на баланс придёт ${formatMoney(order.bloggerPayout)} (оплата через сайт минус сбор платформы).`;

  return (
    <Card className="order__step" aria-labelledby={`${name}-title`}>
      <h2 id={`${name}-title`}>Решение</h2>
      <form className="resolve" onSubmit={submit} noValidate>
        <fieldset className="resolve__choice" aria-describedby={errors.decision ? `${name}-decision` : undefined}>
          <legend className="field__label">Кому уходят деньги</legend>
          <label className="resolve__option">
            <input type="radio" name={name} checked={decision === 'blogger'} onChange={() => setDecision('blogger')} />
            <span>
              Оплатить блогеру — пост соответствует задаче
              <span className="order__muted"> ({formatMoney(order.bloggerPayout)} после сбора)</span>
            </span>
          </label>
          <label className="resolve__option">
            <input type="radio" name={name} checked={decision === 'company'} onChange={() => setDecision('company')} />
            <span>
              Вернуть деньги компании — пост не по задаче или удалён
              <span className="order__muted"> ({formatMoney(onlinePart(order))})</span>
            </span>
          </label>
          {errors.decision && (
            <span id={`${name}-decision`} className="field__error" role="alert">
              {errors.decision}
            </span>
          )}
        </fieldset>
        <TextArea
          label="Комментарий для обеих сторон"
          rows={3}
          maxLength={COMMENT_MAX}
          value={comment}
          hint="Что проверили и почему так решили. Его увидят компания и блогер."
          error={errors.comment}
          onChange={(event) => setComment(event.target.value)}
        />
        <div className="order__actions">
          <Button type="submit">Вынести решение</Button>
        </div>
      </form>

      <Modal
        open={confirming}
        title="Решение окончательное"
        onClose={() => setConfirming(false)}
        actions={
          <>
            <Button variant="secondary" onClick={() => setConfirming(false)}>
              Вернуться
            </Button>
            <Button loading={resolve.isPending} loadingLabel="Сохраняем решение" onClick={() => resolve.mutate()}>
              Подтвердить решение
            </Button>
          </>
        }
      >
        {resolve.isError && <FormAlert>{describeError(resolve.error)}</FormAlert>}
        <p>{outcome} Отменить решение будет нельзя.</p>
      </Modal>
    </Card>
  );
}
