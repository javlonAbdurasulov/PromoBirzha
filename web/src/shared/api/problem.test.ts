import { toApiError } from './problem';

const problemResponse = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } });

describe('toApiError', () => {
  it('берёт traceId, code и ошибки полей из ProblemDetails', async () => {
    const error = await toApiError(
      problemResponse(400, {
        title: 'One or more validation errors occurred.',
        status: 400,
        traceId: 'b31f719da9fed0ed259bec3b44574f39',
        code: 'profile.invalid',
        errors: { 'prices.post': ['Цена должна быть больше нуля.'] },
      }),
    );

    expect(error.kind).toBe('problem');
    expect(error.status).toBe(400);
    expect(error.traceId).toBe('b31f719da9fed0ed259bec3b44574f39');
    expect(error.code).toBe('profile.invalid');
    expect(error.fieldErrors['prices.post']).toEqual(['Цена должна быть больше нуля.']);
  });

  it('не показывает человеку текст ошибки сервера', async () => {
    const error = await toApiError(problemResponse(500, { title: 'NullReferenceException at Foo.Bar', status: 500 }));

    expect(error.message).not.toContain('NullReference');
    expect(error.message).toMatch(/сервере/);
  });

  it('переживает ответ без JSON', async () => {
    const error = await toApiError(new Response('Bad gateway', { status: 502 }));

    expect(error.status).toBe(502);
    expect(error.traceId).toBeUndefined();
    expect(error.fieldErrors).toEqual({});
  });
});
