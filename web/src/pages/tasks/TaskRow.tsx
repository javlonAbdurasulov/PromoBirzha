import { Link } from 'react-router';
import { topicLabel } from '@/features/catalog/topics';
import { TrustLine } from '@/features/reviews/TrustLine';
import { budgetFor, repliesText, replyStatus, taskDay, taskStatus, whereText } from '@/features/tasks/taskText';
import type { AdTask } from '@/shared/api/types';
import { formatMoney } from '@/shared/money/formatMoney';
import { useBackState } from '@/shared/ui';

/**
 * Задание в списке: один ряд, поля в одном порядке, чтобы сравнивать глазами. Блогеру — от кого и что с его откликом,
 * компании — сколько откликов ждут решения.
 */
export function TaskRow({ task, viewer }: { task: AdTask; viewer: 'blogger' | 'company' }) {
  const back = useBackState('Задания');
  const status = viewer === 'company' ? taskStatus(task) : task.myReply ? replyStatus(task.myReply, task) : null;
  return (
    <li>
      <Link className="task-row" to={`/tasks/${task.id}`} state={back}>
        <span className="task-row__main">
          <strong className="task-row__title">{task.title}</strong>
          <span className="task-row__where">
            {whereText(task)}. {topicLabel(task.topic)}
          </span>
          {viewer === 'blogger' && (
            <span className="task-row__company">
              {task.company.name}
              <TrustLine trust={task.company.trust} newcomer="Новая на платформе" />
            </span>
          )}
        </span>
        <span className="task-row__money">
          <strong>{formatMoney(task.budget)}</strong>
          <span>{budgetFor(task)}</span>
        </span>
        <span className="task-row__foot">
          {status && <span className={`order-status order-status--${status.tone}`}>{status.label}</span>}
          <span>{task.state === 'open' ? `Выход до ${taskDay(task.publishBy)}` : `Срок был до ${taskDay(task.publishBy)}`}</span>
          <span>{repliesText(task)}</span>
        </span>
      </Link>
    </li>
  );
}
