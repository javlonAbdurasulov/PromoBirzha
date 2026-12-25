import { waitFor } from '@testing-library/react';
import { mockSignedIn } from '@/mocks/auth';
import { queryClient } from '@/shared/api/queryClient';
import type { Me } from '@/shared/api/types';
import { readDraft, saveDraft } from './drafts';
import { logout, startSession } from './lifecycle';
import { getAccessToken, getSession, setSession } from './session';

const company: Me = {
  id: '0190f7a4-0000-7000-8000-000000000002',
  email: 'company@example.com',
  role: 'company',
  emailConfirmed: true,
  twoFactorEnabled: false,
  hasPassword: true,
};

const storageText = () =>
  [sessionStorage, localStorage]
    .flatMap((storage) => Array.from({ length: storage.length }, (_, i) => storage.getItem(storage.key(i) ?? '') ?? ''))
    .join('|');

describe('жизненный цикл входа', () => {
  it('после перезагрузки восстанавливает вход по cookie, а токен не кладёт в хранилище', async () => {
    mockSignedIn('company@example.com');

    await startSession();

    const session = getSession();
    expect(session.status).toBe('authenticated');
    const token = getAccessToken();
    expect(token).not.toBeNull();
    expect(storageText()).not.toContain(token);
  });

  it('без cookie становится гостем', async () => {
    await startSession();

    expect(getSession()).toEqual({ status: 'anonymous' });
  });

  it('выход чистит токен, кэш запросов и черновики', async () => {
    mockSignedIn('company@example.com');
    setSession('token', company);
    queryClient.setQueryData(['orders'], [{ id: 1 }]);
    saveDraft('profile', { name: 'черновик' });

    await logout();

    expect(getSession()).toEqual({ status: 'anonymous' });
    expect(getAccessToken()).toBeNull();
    expect(queryClient.getQueryData(['orders'])).toBeUndefined();
    expect(readDraft('profile')).toBeNull();
  });

  it('выход в соседней вкладке завершает сессию и здесь', async () => {
    await startSession();
    setSession('token', company);
    queryClient.setQueryData(['orders'], [{ id: 1 }]);

    const otherTab = new BroadcastChannel('promobirzha-auth');
    otherTab.postMessage({ type: 'logout' });

    await waitFor(() => expect(getSession()).toEqual({ status: 'anonymous' }));
    expect(queryClient.getQueryData(['orders'])).toBeUndefined();
    otherTab.close();
  });
});
