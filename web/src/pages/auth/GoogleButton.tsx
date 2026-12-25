import { useState } from 'react';
import { startGoogle, type StartGoogle } from '@/features/auth/google';
import { describeError } from '@/features/auth/serverErrors';
import { Button } from '@/shared/ui';

/** «Продолжить с Google». prepare возвращает null, если форма ещё не готова (роль, согласия). */
export function GoogleButton({ prepare, onError }: { prepare: () => Promise<StartGoogle | null>; onError: (text: string | null) => void }) {
  const [leaving, setLeaving] = useState(false);

  const start = async () => {
    onError(null);
    const body = await prepare();
    if (!body) return;
    setLeaving(true);
    try {
      await startGoogle(body);
    } catch (error) {
      setLeaving(false);
      onError(describeError(error));
    }
  };

  return (
    <Button type="button" variant="secondary" fullWidth loading={leaving} loadingLabel="Открываем Google" onClick={() => void start()}>
      Продолжить с Google
    </Button>
  );
}
