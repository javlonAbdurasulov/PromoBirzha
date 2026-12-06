import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { authApi } from '@/features/auth/authApi';
import { describeEdition, legalKeys } from '@/features/auth/edition';
import { DOCUMENTS, type LegalDocumentKind } from './documents';
import './legal.css';

/** Документ целиком: редакция — та же, на которую дают согласие при регистрации. */
function LegalDocumentPage({ kind }: { kind: LegalDocumentKind }) {
  const document = DOCUMENTS[kind];
  const versions = useQuery({ queryKey: legalKeys.versions, queryFn: authApi.legalVersions, staleTime: Infinity });
  const version = kind === 'terms' ? versions.data?.termsVersion : versions.data?.privacyVersion;
  const other: LegalDocumentKind = kind === 'terms' ? 'privacy' : 'terms';

  return (
    <article className="page page--narrow legal" aria-labelledby="legal-title">
      <header className="legal__head">
        <h1 id="legal-title" className="page__title">
          {document.title}
        </h1>
        {version && <p className="legal__edition">Редакция {describeEdition(version)}</p>}
        <p className="legal__draft">Черновик: текст проверяет юрист до запуска площадки.</p>
        <p className="page__lead">{document.lead}</p>
      </header>
      <ol className="legal__sections">
        {document.sections.map((section) => (
          <li key={section.heading}>
            <h2>{section.heading}</h2>
            {section.paragraphs.map((paragraph) => (
              <p key={paragraph}>{paragraph}</p>
            ))}
          </li>
        ))}
      </ol>
      <p className="legal__other">
        См. также: <Link to={`/legal/${other}`}>{DOCUMENTS[other].title.toLowerCase()}</Link>
      </p>
    </article>
  );
}

export function TermsPage() {
  return <LegalDocumentPage kind="terms" />;
}

export function PrivacyPage() {
  return <LegalDocumentPage kind="privacy" />;
}
