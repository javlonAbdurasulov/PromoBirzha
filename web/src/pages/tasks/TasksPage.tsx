import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router';
import { isTopicCode, TOPICS } from '@/features/catalog/topics';
import { PLATFORMS } from '@/features/catalog/catalogFilters';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { taskKeys, tasksApi, type FeedFilters } from '@/features/tasks/tasksApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AdTask, PlatformCode } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { plural } from '@/shared/lib/format';
import { Button, EmptyState, ErrorState, Select, Skeleton } from '@/shared/ui';
import { TaskRow } from './TaskRow';
import '../orders/orders.css';
import './tasks.css';

const LEFT = { one: 'новый отклик', few: 'новых отклика', many: 'новых откликов' };

/** «Задания»: блогеру — лента и его отклики, компании — её задания. */
export function TasksPage() {
  const session = useSession();
  return session.status === 'authenticated' && session.user.role === 'company' ? <CompanyTasks /> : <BloggerTasks />;
}

function CompanyTasks() {
  const tasks = useQuery({ queryKey: taskKeys.mine, queryFn: tasksApi.mine });
  const open = (tasks.data ?? []).filter((task) => task.state === 'open');
  const done = (tasks.data ?? []).filter((task) => task.state !== 'open');

  return (
    <div className="page tasks">
      <header className="tasks__head">
        <div>
          <h1 className="page__title">Задания</h1>
          <p className="page__lead">Опишите рекламу и бюджет — блогеры откликнутся со своей ценой и днём, а вы выберете.</p>
        </div>
        <Link className="btn btn--primary" to="/tasks/new">
          <span className="btn__label">Новое задание</span>
        </Link>
      </header>
      {tasks.isPending && <ListSkeleton />}
      {tasks.isError && <LoadError error={tasks.error} onRetry={() => void tasks.refetch()} />}
      {tasks.isSuccess && tasks.data.length === 0 && (
        <EmptyState
          title="Заданий пока нет"
          description="Например: «Открываем кафе в Ташкенте, нужны 5 блогеров, бюджет 3 млн». Размещение бесплатное, деньги заморозятся, только когда вы выберете блогера."
        />
      )}
      {open.length > 0 && <Group title="Открытые" tasks={open} />}
      {done.length > 0 && <Group title="Закрытые" tasks={done} />}
    </div>
  );
}

function Group({ title, tasks }: { title: string; tasks: AdTask[] }) {
  return (
    <section className="tasks__group" aria-label={title}>
      <h2>{title}</h2>
      <ul className="tasks__list">
        {tasks.map((task) => (
          <TaskRow key={task.id} task={task} viewer="company" />
        ))}
      </ul>
    </section>
  );
}

function BloggerTasks() {
  const [params, setParams] = useSearchParams();
  const showReplied = params.get('show') === 'replied';
  const set = (patch: Record<string, string | null>) =>
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        for (const [key, value] of Object.entries(patch)) {
          if (value) next.set(key, value);
          else next.delete(key);
        }
        return next;
      },
      { replace: !('page' in patch) || patch['page'] === null },
    );

  return (
    <div className="page tasks">
      <header>
        <h1 className="page__title">Задания</h1>
        <p className="page__lead">Компании ищут блогеров. Назовите свою цену и день — если вас выберут, заказ появится сразу.</p>
      </header>
      <div className="tasks__switch" role="group" aria-label="Что показать">
        <button type="button" className="tasks__switch-item" aria-pressed={!showReplied} onClick={() => set({ show: null, page: null })}>
          Открытые задания
        </button>
        <button type="button" className="tasks__switch-item" aria-pressed={showReplied} onClick={() => set({ show: 'replied', page: null })}>
          Мои отклики
        </button>
      </div>
      {showReplied ? <Replied /> : <Feed params={params} set={set} />}
    </div>
  );
}

function readFilters(params: URLSearchParams): FeedFilters {
  const platform = params.get('platform');
  const topic = params.get('topic');
  const page = Number(params.get('page'));
  return {
    platform: PLATFORMS.includes(platform as PlatformCode) ? (platform as PlatformCode) : null,
    topic: isTopicCode(topic) ? topic : null,
    page: Number.isInteger(page) && page >= 1 && page <= 500 ? page : 1,
  };
}

function Feed({ params, set }: { params: URLSearchParams; set: (patch: Record<string, string | null>) => void }) {
  const filters = readFilters(params);
  const feed = useQuery({ queryKey: taskKeys.feed(filters), queryFn: () => tasksApi.feed(filters), placeholderData: keepPreviousData });
  const filtered = filters.platform !== null || filters.topic !== null;
  const total = toNumber(feed.data?.total) ?? 0;
  const pageSize = toNumber(feed.data?.pageSize) ?? 20;
  const left = toNumber(feed.data?.repliesLeftToday);

  return (
    <>
      <div className="tasks__filters">
        <Select
          label="Площадка"
          value={filters.platform ?? ''}
          options={[{ value: '', label: 'Все площадки' }, ...PLATFORMS.map((code) => ({ value: code, label: PLATFORM_LABEL[code] }))]}
          onChange={(event) => set({ platform: event.target.value || null, page: null })}
        />
        <Select
          label="Тематика"
          value={filters.topic ?? ''}
          options={[{ value: '', label: 'Все тематики' }, ...TOPICS.map((topic) => ({ value: topic.code, label: topic.label }))]}
          onChange={(event) => set({ topic: event.target.value || null, page: null })}
        />
      </div>
      {left !== null && (
        <p className="tasks__note">
          {left > 0 ? `Сегодня можно отправить ещё ${plural(left, LEFT)}.` : 'На сегодня новые отклики закончились — продолжите завтра. Уже отправленные можно менять.'}
        </p>
      )}
      {feed.isPending && <ListSkeleton />}
      {feed.isError && <LoadError error={feed.error} onRetry={() => void feed.refetch()} />}
      {feed.isSuccess && feed.data.items.length === 0 && (
        <EmptyState
          title={filtered ? 'С такими фильтрами заданий нет' : 'Открытых заданий пока нет'}
          description={filtered ? 'Выберите другую площадку или тематику.' : 'Как только компания разместит задание, оно появится здесь.'}
          action={
            filtered ? (
              <Button variant="secondary" onClick={() => set({ platform: null, topic: null, page: null })}>
                Сбросить фильтры
              </Button>
            ) : undefined
          }
        />
      )}
      {feed.isSuccess && feed.data.items.length > 0 && (
        <ul className="tasks__list" aria-label="Открытые задания" aria-busy={feed.isPlaceholderData}>
          {feed.data.items.map((task) => (
            <TaskRow key={task.id} task={task} viewer="blogger" />
          ))}
        </ul>
      )}
      {total > pageSize && (
        <div className="tasks__pager">
          {filters.page > 1 && (
            <Button variant="ghost" onClick={() => set({ page: String(filters.page - 1) })}>
              Новее
            </Button>
          )}
          {filters.page * pageSize < total && (
            <Button variant="secondary" onClick={() => set({ page: String(filters.page + 1) })}>
              Раньше
            </Button>
          )}
        </div>
      )}
    </>
  );
}

function Replied() {
  const tasks = useQuery({ queryKey: taskKeys.replied, queryFn: tasksApi.replied });
  if (tasks.isPending) return <ListSkeleton />;
  if (tasks.isError) return <LoadError error={tasks.error} onRetry={() => void tasks.refetch()} />;
  if (tasks.data.length === 0) {
    return <EmptyState title="Вы ещё не откликались" description="Откройте подходящее задание и предложите свою цену и день." />;
  }
  return (
    <ul className="tasks__list" aria-label="Мои отклики">
      {tasks.data.map((task) => (
        <TaskRow key={task.id} task={task} viewer="blogger" />
      ))}
    </ul>
  );
}

function ListSkeleton() {
  return (
    <div className="tasks__list" aria-hidden="true">
      <Skeleton height={112} />
      <Skeleton height={112} />
      <Skeleton height={112} />
    </div>
  );
}

function LoadError({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  return <ErrorState error={error instanceof ApiError ? error : new ApiError('unexpected', 'Не удалось загрузить задания.')} onRetry={onRetry} />;
}
