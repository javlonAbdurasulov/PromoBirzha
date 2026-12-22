import { useQuery } from '@tanstack/react-query';
import { useParams, Link } from 'react-router';
import { topicLabel } from '@/features/catalog/topics';
import { keepText } from '@/features/profile/stats';
import { TrustLine } from '@/features/reviews/TrustLine';
import { taskKeys, tasksApi } from '@/features/tasks/tasksApi';
import { budgetText, repliesText, taskDay, taskStatus, whereText } from '@/features/tasks/taskText';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import { useSession } from '@/shared/auth';
import { BackLink, Card, EmptyState, ErrorState, Skeleton, useBackState } from '@/shared/ui';
import { CompanyReplies } from './CompanyReplies';
import { MyReply } from './MyReply';
import '../orders/orders.css';
import './tasks.css';

/** Одно задание: блогеру — условия, компания и форма отклика; компании — её отклики. */
export function TaskPage() {
  const { taskId = '' } = useParams();
  const session = useSession();
  const isCompany = session.status === 'authenticated' && session.user.role === 'company';
  const back = useBackState('Задание');
  const task = useQuery({
    queryKey: taskKeys.one(taskId),
    queryFn: () => tasksApi.get(taskId),
    retry: (count, error) => !(error instanceof ApiError && error.status === 404) && count < 2,
  });

  if (task.isPending) {
    return (
      <div className="page order" aria-busy="true">
        <Skeleton height={60} />
        <Skeleton height={240} />
      </div>
    );
  }

  if (task.isError) {
    return (
      <div className="page order">
        <BackLink to="/tasks" label="Задания" />
        {task.error instanceof ApiError && task.error.status === 404 ? (
          <EmptyState title="Задание не найдено" description="Его разместила другая компания или ссылка набрана с ошибкой." />
        ) : (
          <ErrorState
            error={task.error instanceof ApiError ? task.error : new ApiError('unexpected', 'Не удалось загрузить задание.')}
            onRetry={() => void task.refetch()}
          />
        )}
      </div>
    );
  }

  const data = task.data;
  const status = taskStatus(data);
  const chosen = toNumber(data.bloggersChosen) ?? 0;
  const keep = toNumber(data.keepDays);
  return (
    <div className="page order">
      <BackLink to="/tasks" label="Задания" />
      <header className="order__head">
        <h1 className="page__title task__title">{data.title}</h1>
        {isCompany && <span className={`order-status order-status--${status.tone}`}>{status.label}</span>}
      </header>
      <p className="page__lead">
        {whereText(data)}. {budgetText(data)}, выход до {taskDay(data.publishBy)}.
      </p>
      <div className="order__layout">
        <div className="order__main">
          {data.myReply && data.myReply.state !== 'withdrawn' && <MyReply task={data} />}
          <Card className="order__section" aria-labelledby="task-brief">
            <h2 id="task-brief">Задача</h2>
            <p className="order__brief task__brief">{data.brief}</p>
          </Card>
          {/* Сначала задача, потом форма: откликаются на то, что прочитали. Отправленный отклик — наоборот, сверху. */}
          {!isCompany && (!data.myReply || data.myReply.state === 'withdrawn') && <MyReply task={data} />}
          {isCompany && <CompanyReplies task={data} />}
        </div>
        <Card className="order__terms" aria-label="Условия">
          {!isCompany && (
            <div className="term">
              <span className="term__label">Компания</span>
              <span className="term__value">
                <Link to={`/companies/${data.company.profileId}`} state={back}>
                  {data.company.name}
                </Link>
              </span>
              <span className="order__muted">
                {data.company.industry}
                {data.company.city && `, ${data.company.city}`}
              </span>
              <span className="order__muted">
                <TrustLine trust={data.company.trust} newcomer="Новая на платформе" />
              </span>
            </div>
          )}
          <Term label="Где">{whereText(data)}</Term>
          <Term label="Тематика">{topicLabel(data.topic)}</Term>
          <Term label="Бюджет">{budgetText(data)}</Term>
          <Term label="Реклама должна выйти">до {taskDay(data.publishBy)}</Term>
          {keep !== null && <Term label="Срок размещения">{keepText(keep)}</Term>}
          <Term label="Уже выбрано">
            {chosen} из {data.bloggersNeeded}
          </Term>
          {!isCompany && <Term label="Отклики">{repliesText(data)}</Term>}
        </Card>
      </div>
    </div>
  );
}

function Term({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="term">
      <span className="term__label">{label}</span>
      <span className="term__value">{children}</span>
    </div>
  );
}
