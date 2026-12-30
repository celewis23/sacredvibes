// Square Point of Sale "mobile web" deep link — opens the Square POS app already on her
// phone with the amount pre-filled. This is the only documented way for a plain web page
// (no native app wrapper) to trigger a charge on her phone, including Tap to Pay, which is
// a setting inside Square POS itself rather than something this URL turns on. There is no
// signature on the callback it redirects to — never trust it for money; the backend
// reconciles the real charge against Square's own payment record (see CheckInController's
// ReconcileTapOnPhoneAsync). Source: developer.squareup.com/docs/pos-api/build-mobile-web
// and .../pos-api/web-technical-reference — the iOS version ("1.3") is consistent across
// both pages; Android's API_VERSION isn't (v2.0 vs v2.1 — this uses v2.0, the technical
// reference's value) and may need adjusting after testing on her actual phone.
const ANDROID_API_VERSION = 'v2.0'
const IOS_API_VERSION = '1.3'

export type SquarePosPlatform = 'ios' | 'android' | 'unsupported'

export function detectSquarePosPlatform(): SquarePosPlatform {
  if (typeof navigator === 'undefined') return 'unsupported'
  const ua = navigator.userAgent
  if (/iPad|iPhone|iPod/.test(ua)) return 'ios'
  if (/android/i.test(ua)) return 'android'
  return 'unsupported'
}

// Packs attemptId + visitId + date into one opaque string Square echoes back to us
// unmodified (iOS `state`, Android REQUEST_METADATA) — this is how the callback page knows
// which visit/attempt to resume, since the registered callback URL itself can't carry a
// query string that varies per-request without risking Square's exact-match check on it.
export function encodePosState(attemptId: string, visitId: string, date: string): string {
  return `${attemptId}:${visitId}:${date}`
}

export function decodePosState(state: string): { attemptId: string; visitId: string; date: string } | null {
  const parts = state.split(':')
  if (parts.length !== 3) return null
  const [attemptId, visitId, date] = parts
  if (!attemptId || !visitId || !date) return null
  return { attemptId, visitId, date }
}

export interface BuildSquarePosLinkOptions {
  platform: 'ios' | 'android'
  amountCents: number
  appId: string
  locationId: string
  callbackUrl: string
  state: string
  note: string
}

export function buildSquarePosUrl(opts: BuildSquarePosLinkOptions): string {
  const { platform, amountCents, appId, locationId, callbackUrl, state, note } = opts

  if (platform === 'ios') {
    const data = {
      amount_money: { amount: String(amountCents), currency_code: 'USD' },
      callback_url: callbackUrl,
      client_id: appId,
      version: IOS_API_VERSION,
      notes: note,
      state,
      location_id: locationId,
      options: { supported_tender_types: ['CREDIT_CARD'] },
    }
    return `square-commerce-v1://payment/create?data=${encodeURIComponent(JSON.stringify(data))}`
  }

  const pairs: [string, string][] = [
    ['action', 'com.squareup.pos.action.CHARGE'],
    ['package', 'com.squareup'],
    ['S.browser_fallback_url', callbackUrl],
    ['S.com.squareup.pos.WEB_CALLBACK_URI', callbackUrl],
    ['S.com.squareup.pos.CLIENT_ID', appId],
    ['S.com.squareup.pos.API_VERSION', ANDROID_API_VERSION],
    ['i.com.squareup.pos.TOTAL_AMOUNT', String(amountCents)],
    ['S.com.squareup.pos.CURRENCY_CODE', 'USD'],
    ['S.com.squareup.pos.TENDER_TYPES', 'TENDER_CARD'],
    ['S.com.squareup.pos.LOCATION_ID', locationId],
    ['S.com.squareup.pos.REQUEST_METADATA', state],
    ['S.com.squareup.pos.NOTE', note],
  ]
  const body = pairs.map(([k, v]) => `${k}=${encodeURIComponent(v)}`).join(';')
  return `intent:#Intent;${body};end`
}

// Android results come back as query params named com.squareup.pos.{RESULT}; iOS comes
// back as a single `data` JSON param. Both are read from the callback page's URL.
export interface SquarePosResult {
  ok: boolean
  state: string | null
  squareTransactionId: string | null
  errorCode: string | null
  errorDescription: string | null
}

export function parseSquarePosCallback(params: URLSearchParams): SquarePosResult {
  const iosData = params.get('data')
  if (iosData) {
    try {
      const parsed = JSON.parse(iosData)
      return {
        ok: parsed.status === 'ok',
        state: typeof parsed.state === 'string' ? parsed.state : null,
        squareTransactionId: parsed.transaction_id ?? null,
        errorCode: parsed.error_code ?? null,
        errorDescription: null,
      }
    } catch {
      return { ok: false, state: null, squareTransactionId: null, errorCode: 'unparseable_callback', errorDescription: null }
    }
  }

  const errorCode = params.get('com.squareup.pos.ERROR_CODE')
  return {
    ok: !errorCode,
    state: params.get('com.squareup.pos.REQUEST_METADATA'),
    squareTransactionId: params.get('com.squareup.pos.SERVER_TRANSACTION_ID'),
    errorCode,
    errorDescription: params.get('com.squareup.pos.ERROR_DESCRIPTION'),
  }
}
