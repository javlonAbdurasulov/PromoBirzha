import { zodResolver } from '@hookform/resolvers/zod';
import { Check, Copy, Download, ShieldCheck, ShieldOff } from 'lucide-react';
import { QRCodeSVG } from 'qrcode.react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import type { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { disableTwoFactorSchema, passwordOnlySchema, totpCodeSchema } from '@/features/auth/schemas';
import { applyServerErrors } from '@/features/auth/serverErrors';
import type { Me, TwoFactorSetup } from '@/shared/api/types';
import { updateUser } from '@/shared/auth';
import { Button, Card, Checkbox, FormAlert, TextField, useToast } from '@/shared/ui';

type Step =
  | { kind: 'idle' }
  | { kind: 'password' }
  | { kind: 'scan'; setup: TwoFactorSetup }
  | { kind: 'codes'; codes: readonly string[] };

const isStaff = (user: Me) => user.role === 'admin' || user.role === 'moderator';

/** Вход с кодом из приложения (TOTP). Включение: пароль → QR-код → проверочный код → коды восстановления. */
export function TwoFactorSection({ user }: { user: Me }) {
  const [step, setStep] = useState<Step>({ kind: 'idle' });

  const finish = () => {
    updateUser({ ...user, twoFactorEnabled: true });
    setStep({ kind: 'idle' });
  };

  return (
    <Card level="panel" className="security__section security__twofactor" aria-labelledby="twofactor-title">
      <div className="security__head">
        <div>
          <h2 id="twofactor-title">Вход с кодом из приложения</h2>
          <p className="security__text">
            Кроме пароля при входе понадобятся 6 цифр из приложения для кодов на вашем телефоне — Google Authenticator,
            Microsoft Authenticator или 2FAS. Даже если пароль украдут, без телефона в аккаунт не войти.
          </p>
        </div>
        <span className={user.twoFactorEnabled && step.kind !== 'codes' ? 'status status--on' : 'status'}>
          {user.twoFactorEnabled && step.kind !== 'codes' ? (
            <>
              <ShieldCheck size={16} strokeWidth={1.75} aria-hidden="true" /> Включена
            </>
          ) : (
            <>
              <ShieldOff size={16} strokeWidth={1.75} aria-hidden="true" /> Выключена
            </>
          )}
        </span>
      </div>

      {isStaff(user) && !user.twoFactorEnabled && (
        <FormAlert>Для администраторов и модераторов код обязателен: без него админка не откроется.</FormAlert>
      )}

      {step.kind === 'idle' && !user.twoFactorEnabled && (
        <div>
          <Button onClick={() => setStep({ kind: 'password' })}>Включить</Button>
        </div>
      )}
      {step.kind === 'password' && (
        <PasswordStep onCancel={() => setStep({ kind: 'idle' })} onReady={(setup) => setStep({ kind: 'scan', setup })} />
      )}
      {step.kind === 'scan' && (
        <ScanStep setup={step.setup} onCancel={() => setStep({ kind: 'idle' })} onEnabled={(codes) => setStep({ kind: 'codes', codes })} />
      )}
      {step.kind === 'codes' && <RecoveryCodesStep codes={step.codes} staff={isStaff(user)} onDone={finish} />}

      {step.kind === 'idle' && user.twoFactorEnabled && !isStaff(user) && <DisableForm user={user} />}
      {step.kind === 'idle' && user.twoFactorEnabled && isStaff(user) && (
        <p className="security__text">Для администраторов и модераторов отключить вход с кодом нельзя.</p>
      )}
    </Card>
  );
}

function PasswordStep({ onCancel, onReady }: { onCancel: () => void; onReady: (setup: TwoFactorSetup) => void }) {
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof passwordOnlySchema>>({ resolver: zodResolver(passwordOnlySchema), defaultValues: { password: '' } });

  const onSubmit = handleSubmit(async ({ password }) => {
    setFormError(null);
    try {
      onReady(await authApi.beginTwoFactor(password));
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['password']));
    }
  });

  return (
    <form className="security__form" onSubmit={onSubmit} noValidate>
      <p className="security__text">Подтвердите, что это вы.</p>
      {formError && <FormAlert>{formError}</FormAlert>}
      <TextField label="Пароль" type="password" autoComplete="current-password" autoFocus error={errors.password?.message} {...register('password')} />
      <div className="security__actions">
        <Button type="submit" loading={isSubmitting} loadingLabel="Проверяем">
          Продолжить
        </Button>
        <Button variant="ghost" onClick={onCancel}>
          Отмена
        </Button>
      </div>
    </form>
  );
}

/** Секрет группами по 4 символа: так его проще переписать вручную. */
const groupSecret = (secret: string) => secret.match(/.{1,4}/g)?.join(' ') ?? secret;

function ScanStep({
  setup,
  onCancel,
  onEnabled,
}: {
  setup: TwoFactorSetup;
  onCancel: () => void;
  onEnabled: (codes: readonly string[]) => void;
}) {
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof totpCodeSchema>>({ resolver: zodResolver(totpCodeSchema), defaultValues: { code: '' } });

  const onSubmit = handleSubmit(async ({ code }) => {
    setFormError(null);
    try {
      const result = await authApi.enableTwoFactor(code);
      onEnabled(result.recoveryCodes);
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['code']));
    }
  });

  return (
    <div className="twofactor-scan">
      <figure className="twofactor-scan__qr">
        <QRCodeSVG value={setup.otpauthUri} size={176} marginSize={2} title="QR-код для приложения-аутентификатора" />
        <figcaption>
          Не получается отсканировать? Введите ключ вручную:
          <code className="twofactor-scan__secret">{groupSecret(setup.secret)}</code>
        </figcaption>
      </figure>
      <form className="security__form" onSubmit={onSubmit} noValidate>
        <ol className="twofactor-steps">
          <li>
            Установите на телефон бесплатное приложение для кодов: <strong>Google Authenticator</strong>, Microsoft Authenticator или
            2FAS (App Store или Google Play).
          </li>
          <li>
            В приложении нажмите «+» → «Сканировать QR-код» и наведите камеру на код слева. Сканируйте именно из приложения, а не
            обычной камерой телефона.
          </li>
          <li>
            В приложении появится строка «ПромоБиржа» с 6 цифрами — они меняются каждые 30 секунд. Введите цифры, которые видите
            сейчас, и нажмите «Включить».
          </li>
        </ol>
        <p className="security__text twofactor-steps__note">
          Отсканировали камерой iPhone и открылись «Пароли»? Так тоже работает: в «Паролях» откройте запись ПромоБиржи — 6 цифр
          будут в строке «Код проверки». Входить потом нужно с этими же цифрами.
        </p>
        {formError && <FormAlert>{formError}</FormAlert>}
        <TextField
          className="code-input"
          label="Код из приложения"
          autoComplete="one-time-code"
          inputMode="numeric"
          autoFocus
          error={errors.code?.message}
          {...register('code')}
        />
        <div className="security__actions">
          <Button type="submit" loading={isSubmitting} loadingLabel="Проверяем код">
            Включить
          </Button>
          <Button variant="ghost" onClick={onCancel}>
            Отмена
          </Button>
        </div>
      </form>
    </div>
  );
}

function RecoveryCodesStep({ codes, staff, onDone }: { codes: readonly string[]; staff: boolean; onDone: () => void }) {
  const toast = useToast();
  const [saved, setSaved] = useState(false);
  const [copied, setCopied] = useState(false);
  const text = codes.join('\n');

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
    } catch {
      toast.show('Не удалось скопировать. Выделите коды и скопируйте вручную.', 'error');
    }
  };

  const download = () => {
    const url = URL.createObjectURL(new Blob([`Коды восстановления ПромоБиржи\n\n${text}\n`], { type: 'text/plain;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'promobirzha-recovery-codes.txt';
    link.click();
    URL.revokeObjectURL(url);
  };

  return (
    <div className="recovery">
      <FormAlert tone="success">
        <strong>Защита включена.</strong>
        <span>
          Сохраните коды восстановления: они нужны, если телефон потеряется. Каждый код срабатывает один раз. Больше мы их не
          покажем.
        </span>
      </FormAlert>
      <ul className="recovery__codes" aria-label="Коды восстановления">
        {codes.map((code) => (
          <li key={code}>
            <code>{code}</code>
          </li>
        ))}
      </ul>
      <div className="security__actions">
        <Button variant="secondary" onClick={copy} icon={copied ? <Check size={16} strokeWidth={1.75} /> : <Copy size={16} strokeWidth={1.75} />}>
          {copied ? 'Скопировано' : 'Скопировать'}
        </Button>
        <Button variant="secondary" onClick={download} icon={<Download size={16} strokeWidth={1.75} />}>
          Скачать файлом
        </Button>
      </div>
      {staff && <FormAlert>Чтобы открыть админку, выйдите и войдите снова — уже с кодом из приложения.</FormAlert>}
      <Checkbox label="Я сохранил коды в надёжном месте" checked={saved} onChange={(event) => setSaved(event.target.checked)} />
      <div>
        <Button onClick={onDone} disabled={!saved}>
          Готово
        </Button>
      </div>
    </div>
  );
}

function DisableForm({ user }: { user: Me }) {
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof disableTwoFactorSchema>>({
    resolver: zodResolver(disableTwoFactorSchema),
    defaultValues: { password: '', code: '' },
  });

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      await authApi.disableTwoFactor(form);
      updateUser({ ...user, twoFactorEnabled: false });
      toast.show('Вход с кодом отключён.', 'success');
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['password', 'code']));
    }
  });

  if (!open) {
    return (
      <div>
        <Button variant="ghost" onClick={() => setOpen(true)}>
          Отключить
        </Button>
      </div>
    );
  }

  return (
    <form className="security__form" onSubmit={onSubmit} noValidate>
      <p className="security__text">Без кода войти в аккаунт сможет любой, кто узнает пароль.</p>
      {formError && <FormAlert>{formError}</FormAlert>}
      <TextField label="Пароль" type="password" autoComplete="current-password" error={errors.password?.message} {...register('password')} />
      <TextField
        className="code-input"
        label="Код из приложения или код восстановления"
        autoComplete="one-time-code"
        error={errors.code?.message}
        {...register('code')}
      />
      <div className="security__actions">
        <Button type="submit" variant="danger" loading={isSubmitting} loadingLabel="Отключаем">
          Отключить вход с кодом
        </Button>
        <Button variant="ghost" onClick={() => setOpen(false)}>
          Отмена
        </Button>
      </div>
    </form>
  );
}
