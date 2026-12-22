import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { VerificationBadge } from '@/entities';
import { describeError } from '@/features/auth/serverErrors';
import { orderKeys } from '@/features/orders/ordersApi';
import { STATUS_LABEL } from '@/features/orders/orderText';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { subscribersText, viewsPeriodText, viewsText } from '@/features/profile/stats';
import { TrustLine } from '@/features/reviews/TrustLine';
import { taskKeys, tasksApi } from '@/features/tasks/tasksApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AdTask, TaskReply } from '@/shared/api/types';
import { formatWeekdayDayMonth } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, ErrorState, FormAlert, Modal, Select, Skeleton, useBackState, useToast } from '@/shared/ui';

type Sort = 'new' | 'price' | 'views';
const SORTS: { value: Sort; label: string }[] = [
  { value: 'new', label: 'Сначала новые' },
  { value: 'price', label: 'Сначала дешевле' },
  { value: 'views', label: 'Сначала больше просмотров' },
];

const views = (reply: TaskReply) => toNumber(reply.blogger?.stats?.averageViews) ?? -1;
const amount = (reply: TaskReply) => Number(reply.price.amount);

function sorted(replies: TaskReply[], sort: Sort): TaskReply[] {
  const list = [...replies];
  if (sort === 'price') return list.sort((a, b) => amount(a) - amount(b));
  if (sort === 'views') return list.sort((a, b) => views(b) - views(a));
  return list.sort((a, b) => b.createdAt.localeCompare(a.createdAt));
}

/** Отклики на своё задание: сначала ждущие решения, затем выбранные, отклонённые — свёрнуты. */
export function CompanyReplies({ task }: { task: AdTask }) {
  const [sort, setSort] = useState<Sort>('new');
  const [closing, setClosing] = useState(false);
  const replies = useQuery({ queryKey: taskKeys.replies(task.id), queryFn: () => tasksApi.replies(task.id) });
  const list = sorted(replies.data ?? [], sort);
  const waiting = list.filter((reply) => reply.state === 'sent');
  const chosen = list.filter((reply) => reply.state === 'chosen');
  const declined = list.filter((reply) => reply.state === 'declined');
  const open = task.state === 'open';

  return (
    <>
      {chosen.length > 0 && (
        <section className="replies" aria-label="Выбранные блогеры">
          <h2>Выбранные блогеры</h2>
          <ul className="replies__list">
            {chosen.map((reply) => (
              <ReplyRow key={reply.id} task={task} reply={reply} />
            ))}
          </ul>
        </section>
      )}
      <section className="replies" aria-label="Отклики">
        <div className="replies__head">
          <h2>
            Отклики {waiting.length > 0 && <span className="orders__count">{waiting.length}</span>}
          </h2>
          {waiting.length > 1 && (
            <Select label="Порядок" value={sort} options={SORTS} onChange={(event) => setSort(event.target.value as Sort)} />
          )}
        </div>
        {replies.isPending && <Skeleton height={140} />}
        {replies.isError && (
          <ErrorState
            error={replies.error instanceof ApiError ? replies.error : new ApiError('unexpected', 'Не удалось загрузить отклики.')}
            onRetry={() => void replies.refetch()}
          />
        )}
        {replies.isSuccess && waiting.length === 0 && (
          <p className="tasks__note">
            {open ? 'Новых откликов нет. Когда блогер откликнется, мы пришлём уведомление.' : 'Приём откликов закончен.'}
          </p>
        )}
        <ul className="replies__list">
          {waiting.map((reply) => (
            <ReplyRow key={reply.id} task={task} reply={reply} canDecide={open} />
          ))}
        </ul>
        {declined.length > 0 && (
          <details className="replies__declined">
            <summary>Отклонённые: {declined.length}</summary>
            <ul className="replies__list">
              {declined.map((reply) => (
                <ReplyRow key={reply.id} task={task} reply={reply} />
              ))}
            </ul>
          </details>
        )}
      </section>
      {open && (
        <div>
          <Button variant="secondary" onClick={() => setClosing(true)}>
            Закрыть задание
          </Button>
          {closing && <CloseDialog task={task} waiting={waiting.length} onClose={() => setClosing(false)} />}
        </div>
      )}
    </>
  );
}

function useRefresh(taskId: string) {
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: taskKeys.one(taskId) }),
      queryClient.invalidateQueries({ queryKey: taskKeys.mine }),
    ]);
}

function ReplyRow({ task, reply, canDecide = false }: { task: AdTask; reply: TaskReply; canDecide?: boolean }) {
  const back = useBackState('Задание');
  const toast = useToast();
  const refresh = useRefresh(task.id);
  const [choosing, setChoosing] = useState(false);
  const decline = useMutation({
    mutationFn: () => tasksApi.decline(task.id, reply.id),
    onSuccess: async () => {
      await refresh();
      toast.show(`Отклик @${reply.handle} отклонён.`, 'success');
    },
  });
  const blogger = reply.blogger;
  const stats = blogger?.stats;
  const reach = stats ? viewsText(stats) : null;

  return (
    <li>
      <Card className="reply" aria-label={`Отклик @${reply.handle}`}>
        <div className="reply__who">
          {blogger ? (
            <Link className="reply__handle" to={`/bloggers/${blogger.profileId}`} state={back}>
              @{reply.handle}
            </Link>
          ) : (
            <strong>@{reply.handle}</strong>
          )}
          {blogger && (
            <span className="order__muted">
              {blogger.niche}
              {blogger.city && `, ${blogger.city}`}
            </span>
          )}
          {blogger && (
            <span className="order__muted">
              <TrustLine trust={blogger.trust} />
            </span>
          )}
        </div>
        <div className="reply__reach">
          {stats ? (
            <>
              {reach && <strong>{reach}</strong>}
              {reach && <span className="order__muted">{viewsPeriodText(stats)}</span>}
              <span className="order__muted">{subscribersText(stats)}</span>
              <VerificationBadge level={stats.statsLevel} />
            </>
          ) : (
            <span className="order__muted">Площадку убрали из профиля</span>
          )}
        </div>
        <div className="reply__offer">
          <strong className="reply__price">{formatMoney(reply.price)}</strong>
          <span>{formatWeekdayDayMonth(reply.publishOn)}</span>
        </div>
        {reply.message && <p className="reply__message">{reply.message}</p>}
        {reply.orderId && (
          <div className="reply__actions">
            <Link to={`/orders/${reply.orderId}`} state={back}>
              Открыть заказ
            </Link>
            {reply.orderState && <span className="order__muted">{STATUS_LABEL[reply.orderState]}</span>}
          </div>
        )}
        {canDecide && (
          <div className="reply__actions">
            <Button onClick={() => setChoosing(true)}>Выбрать</Button>
            <Button variant="ghost" loading={decline.isPending} loadingLabel="Отклоняем" onClick={() => decline.mutate()}>
              Отклонить
            </Button>
            {decline.isError && <FormAlert>{describeError(decline.error)}</FormAlert>}
          </div>
        )}
      </Card>
      {choosing && <ChooseDialog task={task} reply={reply} onClose={() => setChoosing(false)} />}
    </li>
  );
}

/** До нажатия видно, сколько заморозится, хватает ли денег и что отменить потом нельзя. */
function ChooseDialog({ task, reply, onClose }: { task: AdTask; reply: TaskReply; onClose: () => void }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const refresh = useRefresh(task.id);
  const wallet = useQuery({ queryKey: walletKeys.wallet, queryFn: paymentsApi.wallet });
  const choose = useMutation({
    mutationFn: () => tasksApi.choose(task.id, reply.id),
    onSuccess: async (order) => {
      queryClient.setQueryData(orderKeys.one(order.id), order);
      await Promise.all([refresh(), queryClient.invalidateQueries({ queryKey: orderKeys.list }), queryClient.invalidateQueries({ queryKey: walletKeys.all })]);
      void navigate(`/orders/${order.id}`);
    },
    onError: () => void refresh(),
  });
  const notEnough = wallet.data ? BigInt(wallet.data.available.amount) < BigInt(reply.price.amount) : false;
  const needsProfile = choose.error instanceof ApiError && choose.error.code === 'order.company_phone_required';

  return (
    <Modal
      open
      title={`Выбрать @${reply.handle}?`}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Не сейчас
          </Button>
          <Button loading={choose.isPending} loadingLabel="Создаём заказ" onClick={() => choose.mutate()}>
            Выбрать за {formatMoney(reply.price)}
          </Button>
        </>
      }
    >
      <p>
        Реклама выйдет {formatWeekdayDayMonth(reply.publishOn)}. Блогер уже согласен, поэтому заказ начнётся сразу, и он увидит ваш телефон.
      </p>
      {notEnough && wallet.data ? (
        <p>
          На балансе {formatMoney(wallet.data.available)} — не хватает. Заказ создастся, и его нужно будет оплатить в течение 24 часов, а если реклама
          выходит раньше — до её дня. До оплаты день может занять другой заказчик.
        </p>
      ) : (
        <p>
          {formatMoney(reply.price)} заморозятся на балансе до выхода рекламы. После этого отменить заказ можно, только если блогер не опубликует её в срок.
        </p>
      )}
      {choose.isError && (
        <FormAlert>
          <span>{describeError(choose.error)}</span>
          {needsProfile && <Link to="/company">Указать телефон</Link>}
        </FormAlert>
      )}
    </Modal>
  );
}

function CloseDialog({ task, waiting, onClose }: { task: AdTask; waiting: number; onClose: () => void }) {
  const toast = useToast();
  const refresh = useRefresh(task.id);
  const close = useMutation({
    mutationFn: () => tasksApi.close(task.id),
    onSuccess: async () => {
      await refresh();
      toast.show('Задание закрыто.', 'success');
      onClose();
    },
  });
  return (
    <Modal
      open
      title="Закрыть задание?"
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Не закрывать
          </Button>
          <Button variant="danger" loading={close.isPending} loadingLabel="Закрываем" onClick={() => close.mutate()}>
            Закрыть задание
          </Button>
        </>
      }
    >
      <p>
        {waiting > 0 ? 'Блогеры, которые ждут решения, получат отказ. ' : ''}Открыть это задание снова не получится. Заказы с уже выбранными блогерами
        продолжатся.
      </p>
      {close.isError && <FormAlert>{describeError(close.error)}</FormAlert>}
    </Modal>
  );
}
