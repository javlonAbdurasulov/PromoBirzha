import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { CounterPitch, CreatePitch, Order, Pitch } from '@/shared/api/types';

export const pitchKeys = {
  all: ['pitches'] as const,
  list: ['pitches', 'list'] as const,
  one: (id: string) => ['pitches', 'one', id] as const,
};

const path = (pitchId: string) => ({ params: { path: { pitchId } } });

export const pitchesApi = {
  list: async (): Promise<Pitch[]> => required((await api.GET('/api/pitches')).data),
  get: async (pitchId: string): Promise<Pitch> => required((await api.GET('/api/pitches/{pitchId}', path(pitchId))).data),
  create: async (body: CreatePitch): Promise<Pitch> => required((await api.POST('/api/pitches', { body })).data),
  counter: async (pitchId: string, body: CounterPitch): Promise<Pitch> =>
    required((await api.POST('/api/pitches/{pitchId}/counter', { ...path(pitchId), body })).data),
  /** round — номер условий на экране: если они сменились, сервер откажет, а не согласится на другую цену. */
  accept: async (pitchId: string, round: number): Promise<Order> =>
    required((await api.POST('/api/pitches/{pitchId}/accept', { ...path(pitchId), body: { round } })).data),
  decline: async (pitchId: string, reason: string | null): Promise<Pitch> =>
    required((await api.POST('/api/pitches/{pitchId}/decline', { ...path(pitchId), body: { reason } })).data),
};
