/** The API refused the request. Carries the stable code from the problem document (API Outline, section 2.6). */
export class ApiError extends Error {
  readonly status: number
  readonly code: string
  readonly title: string
  readonly detail?: string
  readonly errors: Record<string, string[]>
  readonly correlationId?: string

  constructor(init: {
    status: number
    code: string
    title: string
    detail?: string
    errors?: Record<string, string[]>
    correlationId?: string
  }) {
    super(init.detail ?? init.title)
    this.name = 'ApiError'
    this.status = init.status
    this.code = init.code
    this.title = init.title
    this.detail = init.detail
    this.errors = init.errors ?? {}
    this.correlationId = init.correlationId
  }
}

/** The server could not be reached at all (as opposed to answering with an error). */
export class NetworkError extends Error {
  constructor(cause?: unknown) {
    super('Cannot reach BrewTrack.')
    this.name = 'NetworkError'
    this.cause = cause
  }
}

interface ProblemBody {
  code?: unknown
  title?: unknown
  detail?: unknown
  errors?: unknown
  correlationId?: unknown
}

/** Builds an ApiError from a failed response, whether or not it carried a problem document. */
export function toApiError(status: number, body: unknown): ApiError {
  const problem: ProblemBody = typeof body === 'object' && body !== null ? (body as ProblemBody) : {}
  const errors: Record<string, string[]> = {}
  if (typeof problem.errors === 'object' && problem.errors !== null) {
    for (const [field, messages] of Object.entries(problem.errors)) {
      if (Array.isArray(messages)) errors[field] = messages.map(String)
    }
  }
  return new ApiError({
    status,
    code: typeof problem.code === 'string' ? problem.code : `HTTP_${status}`,
    title: typeof problem.title === 'string' ? problem.title : 'Request failed',
    detail: typeof problem.detail === 'string' ? problem.detail : undefined,
    errors,
    correlationId: typeof problem.correlationId === 'string' ? problem.correlationId : undefined,
  })
}
