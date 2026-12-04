import { z } from 'zod';

/** Те же правила, что на сервере (AuthValidation.cs): подсказка сразу, сервер всё равно проверит. */
export const PASSWORD_MIN = 10;
export const PASSWORD_MAX = 128;

export const emailSchema = z
  .string()
  .trim()
  .min(1, { error: 'Введите почту.' })
  .max(254, { error: 'Слишком длинный адрес.' })
  .pipe(z.email({ error: 'Введите почту в формате name@example.com.' }));

export const newPasswordSchema = z
  .string()
  .min(PASSWORD_MIN, { error: `Пароль должен быть не короче ${PASSWORD_MIN} символов.` })
  .max(PASSWORD_MAX, { error: `Пароль должен быть не длиннее ${PASSWORD_MAX} символов.` })
  .refine((value) => value.trim().length > 0, { error: 'Пароль не может состоять только из пробелов.' });

const requiredPassword = z.string().min(1, { error: 'Введите пароль.' });

export const loginSchema = z.object({
  email: emailSchema,
  password: requiredPassword,
});

export const secondFactorSchema = z.object({
  code: z
    .string()
    .trim()
    .min(6, { error: 'Введите 6 цифр из приложения или код восстановления.' }),
});

export const registerSchema = z
  .object({
    accountType: z.enum(['blogger', 'company'], { error: 'Выберите, кто вы: блогер или компания.' }),
    email: emailSchema,
    password: newPasswordSchema,
    acceptTerms: z.boolean().refine((accepted) => accepted, { error: 'Без согласия с соглашением зарегистрироваться нельзя.' }),
    acceptPrivacy: z
      .boolean()
      .refine((accepted) => accepted, { error: 'Без согласия на обработку данных зарегистрироваться нельзя.' }),
    /** Рассылки — отдельно и по желанию: без этой галочки аккаунт работает так же. */
    acceptMarketing: z.boolean(),
  })
  .refine((form) => form.password.trim().toLowerCase() !== form.email.toLowerCase(), {
    path: ['password'],
    error: 'Пароль не должен совпадать с почтой.',
  });

export const emailOnlySchema = z.object({ email: emailSchema });

export const resetPasswordSchema = z
  .object({
    newPassword: newPasswordSchema,
    repeatPassword: z.string(),
  })
  .refine((form) => form.newPassword === form.repeatPassword, {
    path: ['repeatPassword'],
    error: 'Пароли не совпадают.',
  });

export const changePasswordSchema = z
  .object({
    currentPassword: requiredPassword,
    newPassword: newPasswordSchema,
  })
  .refine((form) => form.currentPassword !== form.newPassword, {
    path: ['newPassword'],
    error: 'Новый пароль должен отличаться от текущего.',
  });

export const passwordOnlySchema = z.object({ password: requiredPassword });

export const totpCodeSchema = z.object({
  code: z
    .string()
    .trim()
    .regex(/^\d{6}$/, { error: 'Введите 6 цифр из приложения.' }),
});

export const disableTwoFactorSchema = z.object({
  password: requiredPassword,
  code: z.string().trim().min(6, { error: 'Введите код из приложения или код восстановления.' }),
});

export const changeEmailSchema = z.object({
  newEmail: emailSchema,
  password: z.string().min(1, { error: 'Введите текущий пароль.' }),
});
