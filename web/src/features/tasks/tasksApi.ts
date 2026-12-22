import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { AdTask, AdTasksPage, CreateAdTask, Order, PlatformCode, SaveTaskReply, TaskReply, TopicCode } from '@/shared/api/types';

export interface FeedFilters {
  platform: PlatformCode | null;
  topic: TopicCode | null;
  page: number;
}

export const taskKeys = {
  all: ['tasks'] as const,
  feed: (filters: FeedFilters) => ['tasks', 'feed', filters] as const,
  mine: ['tasks', 'mine'] as const,
  replied: ['tasks', 'replied'] as const,
  one: (id: string) => ['tasks', 'one', id] as const,
  replies: (id: string) => ['tasks', 'one', id, 'replies'] as const,
};

const path = (taskId: string) => ({ params: { path: { taskId } } });
const replyPath = (taskId: string, replyId: string) => ({ params: { path: { taskId, replyId } } });

export const tasksApi = {
  feed: async ({ platform, topic, page }: FeedFilters): Promise<AdTasksPage> =>
    required((await api.GET('/api/tasks', { params: { query: { ...(platform && { platform }), ...(topic && { topic }), page } } })).data),

  mine: async (): Promise<AdTask[]> => required((await api.GET('/api/tasks/mine')).data),

  replied: async (): Promise<AdTask[]> => required((await api.GET('/api/tasks/replied')).data),

  get: async (taskId: string): Promise<AdTask> => required((await api.GET('/api/tasks/{taskId}', path(taskId))).data),

  create: async (body: CreateAdTask): Promise<AdTask> => required((await api.POST('/api/tasks', { body })).data),

  close: async (taskId: string): Promise<AdTask> => required((await api.POST('/api/tasks/{taskId}/close', path(taskId))).data),

  replies: async (taskId: string): Promise<TaskReply[]> => required((await api.GET('/api/tasks/{taskId}/replies', path(taskId))).data),

  /** Откликнуться или изменить отклик, пока компания не решила. */
  reply: async (taskId: string, body: SaveTaskReply): Promise<AdTask> =>
    required((await api.PUT('/api/tasks/{taskId}/my-reply', { ...path(taskId), body })).data),

  withdraw: async (taskId: string): Promise<AdTask> => required((await api.DELETE('/api/tasks/{taskId}/my-reply', path(taskId))).data),

  /** Выбрать блогера: возвращает принятый заказ (или ждущий оплаты, если на балансе не хватило). */
  choose: async (taskId: string, replyId: string): Promise<Order> =>
    required((await api.POST('/api/tasks/{taskId}/replies/{replyId}/choose', replyPath(taskId, replyId))).data),

  decline: async (taskId: string, replyId: string): Promise<void> => {
    await api.POST('/api/tasks/{taskId}/replies/{replyId}/decline', replyPath(taskId, replyId));
  },
};
