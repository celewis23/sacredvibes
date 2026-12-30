'use client'

import { useEffect, useRef, useState } from 'react'
import Script from 'next/script'

declare global {
  interface Window {
    Square?: {
      payments: (appId: string, locationId: string) => Promise<SquarePayments>
    }
  }
}

interface SquarePayments {
  card: () => Promise<SquareCard>
}

interface SquareCard {
  attach: (selector: string) => Promise<void>
  destroy: () => Promise<void>
  tokenize: (details?: Record<string, unknown>) => Promise<{
    status: string
    token?: string
    errors?: { message: string }[]
  }>
}

const APP_ID = process.env.NEXT_PUBLIC_SQUARE_APPLICATION_ID ?? ''
const LOCATION_ID = process.env.NEXT_PUBLIC_SQUARE_LOCATION_ID ?? ''
const SDK_URL = process.env.NEXT_PUBLIC_SQUARE_ENVIRONMENT === 'sandbox'
  ? 'https://sandbox.web.squarecdn.com/v1/square.js'
  : 'https://web.squarecdn.com/v1/square.js'

// Exposes a tokenize() callback via onReady so the parent (PayPanel) stays in
// control of when to charge. Not configured in this environment yet if
// APP_ID/LOCATION_ID are blank — callers should check `configured` first.
export default function SquareCardInput({ onReady }: { onReady: (tokenize: () => Promise<{ token?: string; error?: string }>) => void }) {
  const containerRef = useRef<HTMLDivElement>(null)
  const cardRef = useRef<SquareCard | null>(null)
  const [scriptLoaded, setScriptLoaded] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const configured = !!APP_ID && !!LOCATION_ID

  useEffect(() => {
    if (!configured || !scriptLoaded || !window.Square) return
    let cancelled = false

    window.Square.payments(APP_ID, LOCATION_ID)
      .then(payments => payments.card())
      .then(async card => {
        if (cancelled) return
        await card.attach('#square-card-container')
        cardRef.current = card
        onReady(async () => {
          const result = await card.tokenize({ sellerKeyedIn: true, customerInitiated: false })
          if (result.status === 'OK' && result.token) return { token: result.token }
          return { error: result.errors?.[0]?.message ?? 'Could not read the card' }
        })
      })
      .catch(() => setError('Could not load card entry. Try Cash or Other instead.'))

    return () => {
      cancelled = true
      cardRef.current?.destroy().catch(() => {})
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [scriptLoaded, configured])

  if (!configured) {
    return <p className="text-sm text-sacred-500">Card entry isn't set up yet — use Cash or Other for now.</p>
  }

  return (
    <div>
      <Script src={SDK_URL} onLoad={() => setScriptLoaded(true)} />
      {error ? (
        <p className="text-sm text-red-600">{error}</p>
      ) : (
        <div id="square-card-container" ref={containerRef} className="min-h-[90px]" />
      )}
    </div>
  )
}
