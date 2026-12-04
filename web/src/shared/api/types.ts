import type { components } from './schema';

/** Короткие имена для DTO из контракта. Руками DTO не описываем — только алиасы на сгенерированные типы. */
type Schemas = components['schemas'];

export type Me = Schemas['MeResponse'];
export type AccountRole = Schemas['AccountRole'];
export type AccountType = Schemas['AccountType'];
export type AuthSession = Schemas['AuthSessionResponse'];
export type LoginResponse = Schemas['LoginResponse'];
export type SessionInfo = Schemas['SessionResponse'];
export type LegalVersions = Schemas['LegalVersionsResponse'];
export type TwoFactorSetup = Schemas['TwoFactorSetupResponse'];
export type TwoFactorEnabled = Schemas['TwoFactorEnabledResponse'];
