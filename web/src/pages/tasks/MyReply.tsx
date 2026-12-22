import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { moneyFromSums } from '@/features/payments/paymentsApi';
import { expandRanges } from '@/features/profile/calendar';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { taskKeys, tasksApi } from '@/features/tasks/tasksApi';
import { replyStatus } from '@/features/tasks/taskText';
import { ApiError } from '@/shared/api/problem';
import type { AdTask, OwnChannel, TaskReply } from '@/shared/api/types';
import { formatWeekdayDayMonth, todayInTashkent } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, FormAlert, Select, Skeleton, TextArea, TextField, useToast } from '@/shared/ui';

const MESSAGE_MAX = 500;

/** Отклик блогера: форма, пока его нет, потом — условия с «Изменить» и «Забрать», потом — чем закончилось. */
export function MyReply({ task }: { task: AdTask }) {
  const reply = task.myReply ?? null;
  const [editing, setEditing] = useState(false);

  if (task.state !== 'open' && (!reply || reply.state === 'withdrawn')) {
    return (
      <Card className="order__step order__step--closed" aria-labelledby="my-reply">
        <h2 id="my-reply">Отклики больше не принимаются</h2>
        <p>Задание закрыто. Посмотрите другие открытые задания.</p>
        <Link to="/tasks">Ко всем заданиям</Link>
      </Card>
    );
  }

  if (!reply || reply.state === 'withdrawn' || editing) return <ReplyForm task={task} reply={reply} onDone={() => setEditing(false)} editing={editing} />;
  return <SentReply task={task} reply={reply} onEdit={() => setEditing(true)} />;
}

/** Свежее задание — в кэш, списки перечитать. */
function useTaskUpdate() {
  const queryClient = useQueryClient();
  return async (task: AdTask) => {
    queryClient.setQueryData(taskKeys.one(task.id), task);
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['tasks', 'feed'] }),
      queryClient.invalidateQueries({ queryKey: taskKeys.replied }),
    ]);
  };
}

function SentReply({ task, reply, onEdit }: { task: AdTask; reply: TaskReply; onEdit: () => void }) {
  const toast = useToast();
  const updated = useTaskUpdate();
  const withdraw = useMutation({
    mutationFn: () => tasksApi.withdraw(task.id),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Отклик забран. Пока задание открыто, можно откликнуться снова.', 'success');
    },
  });
  const status = replyStatus(reply, task);
  const waiting = reply.state === 'sent' && task.state === 'open';

  return (
    <Card className={`order__step order__step--${reply.state === 'chosen' ? 'done' : waiting ? 'active' : 'closed'}`} aria-labelledby="my-reply">
      <h2 id="my-reply">Ваш отклик</h2>
      <div>
        <span className={`order-status order-status--${status.tone}`}>{status.label}</span>
      </div>
      <p>
        <strong>{formatMoney(reply.price)}</strong>, @{reply.handle}, {formatWeekdayDayMonth(reply.publishOn)}
      </p>
      {reply.message && <p className="order__brief task__brief">{reply.message}</p>}
      {reply.state === 'chosen' && reply.orderId && (
        <div>
          <Link className="btn btn--primary" to={`/orders/${reply.orderId}`}>
            <span className="btn__label">Открыть заказ</span>
          </Link>
        </div>
      )}
      {waiting && (
        <>
          <p className="order__muted">Держите этот день свободным. Если вас выберут, заказ появится сразу, без отдельного согласия.</p>
          {withdraw.isError && <FormAlert>{describeError(withdraw.error)}</FormAlert>}
          <div className="order__actions">
            <Button variant="secondary" onClick={onEdit}>
              Изменить
            </Button>
            <Button variant="ghost" loading={withdraw.isPending} loadingLabel="Забираем" onClick={() => withdraw.mutate()}>
              Забрать отклик
            </Button>
          </div>
        </>
      )}
    </Card>
  );
}

/** Свободные дни площадки, которые подходят заданию. */
const daysFor = (channel: OwnChannel | undefined, task: AdTask, today: string) =>
  [...expandRanges(channel?.availability ?? [])].filter((day) => day >= today && day <= task.publishBy).sort();

function ReplyForm({ task, reply, editing, onDone }: { task: AdTask; reply: TaskReply | null; editing: boolean; onDone: () => void }) {
  const toast = useToast();
  const updated = useTaskUpdate();
  const profile = useQuery({ queryKey: profileKeys.blogger, queryFn: profileApi.ownBlogger });
  const [channelId, setChannelId] = useState(reply?.channelId ?? '');
  const [price, setPrice] = useState(reply ? groupDigits(minorToSums(reply.price.amount)) : '');
  const [day, setDay] = useState(reply?.publishOn ?? '');
  const [message, setMessage] = useState(reply?.message ?? '');
  const [errors, setErrors] = useState<{ price?: string; publishOn?: string }>({});

  const onPlatform = (profile.data?.channels ?? []).filter((channel) => channel.platform === task.platform);
  const verified = onPlatform.filter((channel) => channel.ownership.status === 'verified');
  const channel = verified.find((item) => item.id === channelId) ?? verified[0];
  const days = daysFor(channel, task, todayInTashkent());
  // Прежний день могли занять или убрать из свободных: тогда просим выбрать заново.
  const chosenDay = days.includes(day) ? day : '';

  const send = useMutation({
    mutationFn: () =>
      tasksApi.reply(task.id, { channelId: channel?.id ?? '', price: moneyFromSums(price), publishOn: chosenDay, message: message.trim() || null }),
    onSuccess: async (next) => {
      await updated(next);
      toast.show(editing ? 'Отклик обновлён.' : 'Отклик отправлен. Мы напишем, когда компания решит.', 'success');
      onDone();
    },
  });

  if (profile.isPending) return <Skeleton height={220} />;

  if (!channel) {
    const [text, to, label] =
      onPlatform.length > 0
        ? [`Откликаться можно только с подтверждённой площадки. Подтвердите свой ${PLATFORM_LABEL[task.platform]} — это один раз.`, '/blogger/channels', 'Подтвердить площадку']
        : profile.data
          ? [`Для этого задания нужен аккаунт в ${PLATFORM_LABEL[task.platform]}. Добавьте его и подтвердите.`, '/blogger/channels', 'Добавить площадку']
          : ['Сначала заполните профиль и добавьте площадку: по ним компания выбирает блогера.', '/blogger', 'Заполнить профиль'];
    return (
      <Card className="order__step" aria-labelledby="my-reply">
        <h2 id="my-reply">Чтобы откликнуться</h2>
        {profile.isError ? <FormAlert>{describeError(profile.error)}</FormAlert> : <p>{text}</p>}
        <div>
          <Link className="btn btn--primary" to={to}>
            <span className="btn__label">{label}</span>
          </Link>
        </div>
      </Card>
    );
  }

  const serverErrors = send.error instanceof ApiError ? send.error.fieldErrors : {};
  const fieldError = (field: string) => serverErrors[field]?.[0];
  const known = ['price', 'publishOn', 'message'].some(fieldError);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    const next: typeof errors = {};
    const minor = sumsToMinor(price);
    if (minor === null) next.price = 'Укажите цену в сумах.';
    else if (BigInt(minor) > BigInt(task.budget.amount)) next.price = `Это больше всего бюджета — ${formatMoney(task.budget)}.`;
    if (!chosenDay) next.publishOn = 'Выберите день выхода.';
    setErrors(next);
    if (Object.keys(next).length === 0) send.mutate();
  };

  return (
    <Card className="order__step" aria-labelledby="my-reply">
      <h2 id="my-reply">{editing ? 'Изменить отклик' : 'Откликнуться'}</h2>
      <p>Назовите свою цену и день. Другие блогеры их не увидят.</p>
      {send.isError && !known && <FormAlert>{describeError(send.error)}</FormAlert>}
      <form className="reply-form" onSubmit={submit} noValidate>
        {verified.length > 1 ? (
          <Select
            label="Аккаунт"
            value={channel.id}
            options={verified.map((item) => ({ value: item.id, label: `@${item.handle}` }))}
            onChange={(event) => setChannelId(event.target.value)}
          />
        ) : (
          <p className="order__muted">
            Аккаунт: {PLATFORM_LABEL[task.platform]} @{channel.handle}
          </p>
        )}
        <div className="task-form__grid">
          <TextField
            label="Ваша цена, сум"
            hint="Вся сумма идёт через сайт. Сбор платформы спишется с вашего баланса после выплаты"
            inputMode="numeric"
            value={price}
            error={errors.price ?? fieldError('price')}
            onChange={(event) => setPrice(groupDigits(event.target.value))}
          />
          {days.length > 0 && (
            <Select
              label="День выхода"
              placeholder="Выберите день"
              hint="Из ваших свободных дат"
              value={chosenDay}
              error={errors.publishOn ?? fieldError('publishOn')}
              options={days.map((value) => ({ value, label: formatWeekdayDayMonth(value) }))}
              onChange={(event) => setDay(event.target.value)}
            />
          )}
        </div>
        {days.length === 0 && (
          <FormAlert>
            <span>У @{channel.handle} нет свободных дней до срока задания.</span>
            <Link to="/blogger/calendar">Отметить свободные даты</Link>
          </FormAlert>
        )}
        <TextArea
          label="Сообщение компании"
          hint="Необязательно: почему вы подходите, что предлагаете"
          rows={3}
          maxLength={MESSAGE_MAX}
          value={message}
          error={fieldError('message')}
          onChange={(event) => setMessage(event.target.value)}
        />
        <div className="order__actions">
          <Button type="submit" loading={send.isPending} loadingLabel="Отправляем" disabled={days.length === 0}>
            {editing ? 'Сохранить' : 'Отправить отклик'}
          </Button>
          {editing && (
            <Button variant="secondary" onClick={onDone}>
              Не менять
            </Button>
          )}
        </div>
      </form>
    </Card>
  );
}
