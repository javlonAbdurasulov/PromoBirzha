import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { FileText } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { Link, useLocation } from 'react-router';
import { authApi } from '@/features/auth/authApi';
import { describeEdition, legalKeys } from '@/features/auth/edition';
import { describeError } from '@/features/auth/serverErrors';
import { logout } from '@/shared/auth';
import { Button, Card, Checkbox, FormAlert } from '@/shared/ui';

/**
 * Новая редакция оферты или политики: пока человек её не примет, кабинет не открывается — вместо него
 * экран с тем, что изменилось. Не удалось узнать статус (сеть, сервер) — пускаем: проверим при следующем заходе.
 * Разделы «Безопасность» и «Мои данные» открыты всегда: несогласный должен иметь возможность выгрузить данные и удалить аккаунт.
 */
export function LegalGate({ children }: { children: ReactNode }) {
  const location = useLocation();
  const status = useQuery({ queryKey: legalKeys.status, queryFn: authApi.legalStatus, staleTime: 10 * 60_000, retry: 1 });

  if (status.data?.updateRequired && !location.pathname.startsWith(ACCOUNT_PATH)) {
    return <ReConsent />;
  }
  return children;
}

/** Безопасность и «Мои данные» открыты всегда. */
const ACCOUNT_PATH = '/account/';
const DATA_PATH = '/account/data';

function ReConsent() {
  const queryClient = useQueryClient();
  const status = useQuery({ queryKey: legalKeys.status, queryFn: authApi.legalStatus });
  const [agreed, setAgreed] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const accept = useMutation({
    mutationFn: authApi.acceptLegal,
    onSuccess: (next) => queryClient.setQueryData(legalKeys.status, next),
    onError: (failure) => {
      setError(describeError(failure));
      setAgreed(false);
      // Редакция могла смениться, пока человек читал: покажем актуальную.
      void queryClient.invalidateQueries({ queryKey: legalKeys.status });
    },
  });

  const legal = status.data;
  if (!legal) return null;

  const termsChanged = legal.acceptedTermsVersion !== legal.termsVersion;
  const privacyChanged = legal.acceptedPrivacyVersion !== legal.privacyVersion;

  return (
    <div className="page reconsent">
      <Card level="panel" className="reconsent__card" aria-labelledby="reconsent-title">
        <div className="reconsent__head">
          <FileText size={24} strokeWidth={1.75} aria-hidden="true" />
          <h1 id="reconsent-title" className="page__title">
            Мы обновили документы
          </h1>
        </div>
        <p className="page__lead">Прочтите новую редакцию и подтвердите согласие — после этого кабинет откроется как обычно.</p>
        <ul className="reconsent__docs">
          {termsChanged && (
            <li>
              <a href="/legal/terms" target="_blank" rel="noopener">
                Пользовательское соглашение
              </a>{' '}
              — редакция {describeEdition(legal.termsVersion)}
            </li>
          )}
          {privacyChanged && (
            <li>
              <a href="/legal/privacy" target="_blank" rel="noopener">
                Политика обработки персональных данных
              </a>{' '}
              — редакция {describeEdition(legal.privacyVersion)}
            </li>
          )}
        </ul>
        {error && <FormAlert>{error}</FormAlert>}
        <Checkbox
          label="Я прочитал(а) новую редакцию и принимаю её"
          checked={agreed}
          onChange={(event) => {
            setAgreed(event.target.checked);
            setError(null);
          }}
        />
        <div className="reconsent__actions">
          <Button
            disabled={!agreed}
            loading={accept.isPending}
            loadingLabel="Сохраняем"
            onClick={() => accept.mutate({ termsVersion: legal.termsVersion, privacyVersion: legal.privacyVersion })}
          >
            Принять и продолжить
          </Button>
          <Button variant="ghost" onClick={() => void logout()}>
            Выйти
          </Button>
        </div>
        <p className="reconsent__note">
          Не согласны — в разделе <Link to={DATA_PATH}>«Мои данные»</Link> можно скачать копию данных и удалить аккаунт.
        </p>
      </Card>
    </div>
  );
}
