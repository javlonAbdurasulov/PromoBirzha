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
export type LegalStatus = Schemas['LegalStatusResponse'];
export type TwoFactorSetup = Schemas['TwoFactorSetupResponse'];
export type TwoFactorEnabled = Schemas['TwoFactorEnabledResponse'];

export type Market = Schemas['MarketResponse'];
export type PlatformInfo = Schemas['PlatformResponse'];
export type PlatformCode = Schemas['PlatformCode'];
export type AdFormatCode = Schemas['AdFormatCode'];
export type TopicCode = Schemas['TopicCode'];
export type StatsLevel = Schemas['StatsLevel'];
export type OwnershipState = Schemas['OwnershipState'];
export type MoneyDto = Schemas['MoneyDto'];
export type DateRange = Schemas['DateRangeDto'];
export type OwnBloggerProfile = Schemas['OwnBloggerProfileResponse'];
export type OwnChannel = Schemas['OwnChannelResponse'];
export type ChannelStats = Schemas['ChannelStatsResponse'];
export type PriceInfo = Schemas['PriceResponse'];
export type PublicBloggerProfile = Schemas['PublicBloggerProfileResponse'];
export type PublicChannel = Schemas['PublicChannelResponse'];
export type BookedSlots = Schemas['BookedSlotsDto'];
export type CompanyProfile = Schemas['CompanyProfileResponse'];
export type PublicCompanyProfile = Schemas['PublicCompanyProfileResponse'];
export type CompanyRequisites = Schemas['SaveCompanyRequisitesRequest'];
export type PendingOwnership = Schemas['PendingOwnershipResponse'];
export type SaveChannel = Schemas['SaveChannelRequest'];
export type PriceItem = Schemas['PriceItemRequest'];

export type Wallet = Schemas['WalletResponse'];
export type Operation = Schemas['OperationResponse'];
export type OperationKind = Schemas['OperationKind'];
export type OperationsPage = Schemas['OperationsPageResponse'];
export type TopUp = Schemas['TopUpResponse'];
export type TopUpState = Schemas['TopUpState'];
/** Способ оплаты пополнения. В контракте enum помечен nullable из-за необязательного поля запроса — здесь без null. */
export type PaymentMethod = NonNullable<Schemas['PaymentMethod']>;
export type ReconciliationReport = Schemas['ReconciliationReportResponse'];
export type Payout = Schemas['PayoutResponse'];
export type PayoutState = Schemas['PayoutState'];
export type PayoutRequisites = Schemas['PayoutRequisites'];
export type StaffPayout = Schemas['StaffPayoutResponse'];
export type LedgerCheck = Schemas['LedgerCheckResponse'];
export type Order = Schemas['OrderResponse'];
export type OrderAddon = Schemas['OrderAddonResponse'];
export type PersonalPrice = Schemas['PersonalPriceResponse'];
export type SetPersonalPrice = Schemas['SetPersonalPriceRequest'];
export type MyPrice = Schemas['MyPriceResponse'];
export type MoneyAmount = Schemas['MoneyDto'];
export type OrderState = Schemas['OrderState'];
export type OrderMessage = Schemas['MessageResponse'];
export type MessagesPage = Schemas['MessagesPageResponse'];
export type OrderSide = Schemas['OrderSideCode'];
export type DisputeDecision = Schemas['DisputeDecision'];
export type Trust = Schemas['TrustResponse'];
export type Review = Schemas['ReviewResponse'];
export type ReviewsPage = Schemas['ReviewsPageResponse'];

export type AppNotification = Schemas['NotificationResponse'];
export type NotificationKind = Schemas['NotificationKind'];
export type NotificationsPage = Schemas['NotificationsPageResponse'];
export type NotificationSettings = Schemas['NotificationSettingsDto'];
export type TelegramStatus = Schemas['TelegramStatusResponse'];
export type TelegramLink = Schemas['TelegramLinkResponse'];
export type AuditEntry = Schemas['AuditEntryResponse'];
export type AuditPage = Schemas['AuditPageResponse'];

export type FilePurpose = Schemas['FilePurposeCode'];
export type FileState = Schemas['FileState'];
export type StoredFileInfo = Schemas['FileResponse'];
export type StartUpload = Schemas['StartUploadResponse'];
export type FileLink = Schemas['FileLinkResponse'];
export type Attachment = Schemas['AttachmentResponse'];
export type StatsReview = Schemas['StatsReviewResponse'];
export type StatsReviewState = Schemas['StatsReviewState'];
export type PendingStatsReview = Schemas['PendingStatsReviewResponse'];
export type SubmitStatsReview = Schemas['SubmitStatsReviewRequest'];
export type ApproveStatsReview = Schemas['ApproveStatsReviewRequest'];

// Статистика и мотивация (ADR 0028)
export type BadgeCode = Schemas['BadgeCode'];
// Генератор добавляет null в сам enum, потому что поле «next» может быть пустым; сам уровень пустым не бывает.
export type LevelCode = NonNullable<Schemas['LevelCode']>;
export type HomeStats = Schemas['HomeStatsResponse'];
export type BloggerHighlight = Schemas['BloggerHighlightResponse'];
export type BloggerInsights = Schemas['BloggerInsightsResponse'];
export type BadgeInfo = Schemas['BadgeResponse'];
export type LevelInfo = Schemas['LevelResponse'];
export type PriceHint = Schemas['PriceHintResponse'];

// Профиль подробнее (ADR 0029)
export type ContentLanguageCode = Schemas['ContentLanguageCode'];
export type ProfileStory = Schemas['ProfileStoryDto'];
export type PortfolioItem = Schemas['PortfolioItemResponse'];

// Профиль, этап 2 (ADR 0030)
export type AudienceInfo = Schemas['AudienceDto'];
export type AudienceCity = Schemas['AudienceCityDto'];
export type AudienceLanguageCode = Schemas['AudienceLanguageCode'];
export type AudienceLanguage = Schemas['AudienceLanguageDto'];
export type ChannelAudience = Schemas['ChannelAudienceResponse'];
export type GalleryImage = Schemas['GalleryImageDto'];

// Задания (ADR 0036)
export type AdTask = Schemas['AdTaskResponse'];
export type AdTaskState = Schemas['AdTaskState'];
export type AdTasksPage = Schemas['AdTasksPageResponse'];
export type CreateAdTask = Schemas['CreateAdTaskRequest'];
export type TaskReply = Schemas['TaskReplyResponse'];
export type SaveTaskReply = Schemas['SaveTaskReplyRequest'];

// Мои блогеры (ADR 0037)
export type MyBlogger = Schemas['MyBloggerResponse'];

// Отчёт по рекламе (ADR 0038)
export type AdReport = Schemas['AdReportResponse'];
export type AdReportPeriod = Schemas['AdReportPeriodResponse'];

// Предложения компаний блогерам (ADR 0039)
export type Offer = Schemas['OfferResponse'];
export type OfferKind = Schemas['OfferKindCode'];
export type OfferMessage = Schemas['OfferMessageResponse'];
export type CreateOffer = Schemas['CreateOfferRequest'];

// Предложения блогеров компаниям, с ценой и торгом (ADR 0040)
export type Pitch = Schemas['PitchResponse'];
export type PitchTerms = Schemas['PitchTermsResponse'];
export type CreatePitch = Schemas['CreatePitchRequest'];
export type CounterPitch = Schemas['CounterPitchRequest'];
