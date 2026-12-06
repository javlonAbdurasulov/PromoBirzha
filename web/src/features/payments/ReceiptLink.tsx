/** Ссылка на электронный чек (сайт налоговой). Открывается в новой вкладке — об этом сказано для скринридера. */
export function ReceiptLink({ href, children }: { href: string; children: string }) {
  return (
    <a href={href} target="_blank" rel="noopener noreferrer">
      {children}
      <span className="visually-hidden"> (откроется в новой вкладке)</span>
    </a>
  );
}
