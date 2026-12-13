import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useState } from 'react';
import { audienceLevelText, audienceLines } from '@/features/profile/audience';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { hasOverview } from '@/features/profile/overview';
import type { PublicBloggerProfile } from '@/shared/api/types';
import { Modal } from '@/shared/ui';
import { StorySection } from './PortfolioGrid';


/** Вкладка «Обзор» (ADR 0030): видео-визитка, галерея аккаунта, аудитория площадок и «О себе». */
export function ProfileOverview({ profile }: { profile: PublicBloggerProfile }) {
  if (!hasOverview(profile)) {
    return <p className="public__muted">Блогер пока не рассказал о себе подробнее. Площадки, цены и даты — на вкладке «Цены и даты».</p>;
  }
  return (
    <>
      {profile.introVideoUrl && (
        <section className="public__section" aria-labelledby="public-intro">
          <h2 id="public-intro">Видео-визитка</h2>
          <video className="public-intro" src={profile.introVideoUrl} controls preload="none" playsInline aria-label={`Видео-визитка: ${profile.displayName}`} />
        </section>
      )}
      <Gallery urls={profile.gallery ?? []} name={profile.displayName} />
      <AudienceBlock profile={profile} />
      <StorySection story={profile.story} />
    </>
  );
}

/** Галерея аккаунта: превью в ряд, по нажатию — крупно, листать стрелками. */
function Gallery({ urls, name }: { urls: string[]; name: string }) {
  const [open, setOpen] = useState<number | null>(null);
  if (urls.length === 0) return null;
  const current = open === null ? null : urls[open];

  return (
    <section className="public__section" aria-labelledby="public-gallery">
      <h2 id="public-gallery">Как выглядит аккаунт</h2>
      <ul className="public-gallery">
        {urls.map((url, index) => (
          <li key={url}>
            <button type="button" className="public-gallery__thumb" onClick={() => setOpen(index)} aria-label={`Открыть картинку ${index + 1} из ${urls.length}`}>
              <img src={url} alt="" loading="lazy" />
            </button>
          </li>
        ))}
      </ul>
      {current && open !== null && (
        <Modal open wide title={`${name}: картинка ${open + 1} из ${urls.length}`} onClose={() => setOpen(null)}>
          <div className="public-gallery__view">
            <img src={current} alt={`Картинка ${open + 1} из галереи аккаунта`} />
            {urls.length > 1 && (
              <div className="public-gallery__nav">
                <button type="button" className="btn btn--ghost" onClick={() => setOpen((open - 1 + urls.length) % urls.length)} aria-label="Предыдущая картинка">
                  <ChevronLeft size={20} strokeWidth={1.75} aria-hidden="true" />
                </button>
                <button type="button" className="btn btn--ghost" onClick={() => setOpen((open + 1) % urls.length)} aria-label="Следующая картинка">
                  <ChevronRight size={20} strokeWidth={1.75} aria-hidden="true" />
                </button>
              </div>
            )}
          </div>
        </Modal>
      )}
    </section>
  );
}

/** Аудитория по площадкам — с пометкой, откуда цифры: со слов блогера или сверено по скриншотам. */
function AudienceBlock({ profile }: { profile: PublicBloggerProfile }) {
  const channels = profile.channels.filter((channel) => channel.audience);
  if (channels.length === 0) return null;
  return (
    <section className="public__section" aria-labelledby="public-audience">
      <h2 id="public-audience">Аудитория</h2>
      <ul className="public-audience">
        {channels.map((channel) =>
          channel.audience ? (
            <li key={channel.id}>
              <p className="public-audience__who">
                {PLATFORM_LABEL[channel.platform]} @{channel.handle}
                <span className="public__muted"> — {audienceLevelText(channel.audience)}</span>
              </p>
              <dl className="audience-lines">
                {audienceLines(channel.audience.audience).map((line) => (
                  <div key={line.label}>
                    <dt>{line.label}</dt>
                    <dd>{line.value}</dd>
                  </div>
                ))}
              </dl>
            </li>
          ) : null,
        )}
      </ul>
    </section>
  );
}
