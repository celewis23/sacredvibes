'use client'

import { Suspense, useEffect, useState } from 'react'
import { useRouter, useSearchParams } from 'next/navigation'
import { Loader2 } from 'lucide-react'
import { checkInApi } from '@/lib/api'
import { decodePosState, parseSquarePosCallback } from '@/lib/squarePos'

function PosCallbackInner() {
  const router = useRouter()
  const searchParams = useSearchParams()
  const [message, setMessage] = useState('Returning to Check In / Out…')

  useEffect(() => {
    let cancelled = false
    async function run() {
      const result = parseSquarePosCallback(searchParams)
      const decoded = result.state ? decodePosState(result.state) : null

      // No verifiable signature on this callback (Square's own docs don't describe one) —
      // we never mark anything paid here. A cancel/decline on her phone just clears the
      // in-progress attempt; the backend's own reconciliation against Square's payment
      // record is what actually confirms a successful charge.
      if (!result.ok && decoded) {
        try { await checkInApi.cancelAttempt(decoded.attemptId) } catch { /* best effort */ }
      }

      if (!cancelled) {
        if (decoded) {
          router.replace(`/admin/check-in?date=${decoded.date}&visit=${decoded.visitId}`)
        } else {
          setMessage("Couldn't tell which visit this was for — go back and check its status.")
          setTimeout(() => router.replace('/admin/check-in'), 2500)
        }
      }
    }
    run()
    return () => { cancelled = true }
  }, [searchParams, router])

  return (
    <div className="h-full flex flex-col items-center justify-center gap-3 text-sacred-500">
      <Loader2 className="animate-spin" size={28} />
      <p className="text-sm">{message}</p>
    </div>
  )
}

export default function SquarePosCallbackPage() {
  return (
    <Suspense fallback={null}>
      <PosCallbackInner />
    </Suspense>
  )
}
