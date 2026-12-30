'use client'

import { Suspense, useMemo, useState } from 'react'
import { useQuery, useQueryClient, useMutation } from '@tanstack/react-query'
import { checkInApi, servicesApi } from '@/lib/api'
import type {
  VisitListItem, VisitDetail, PaymentMethod, OtherPaymentType, CheckoutLineKind,
} from '@/types'
import { format } from 'date-fns'
import {
  X, Plus, Minus, Check, UserX, Undo2, ChevronRight, Smartphone, CreditCard,
  Banknote, MoreHorizontal, Loader2, QrCode,
} from 'lucide-react'
import { clsx } from 'clsx'
import Card from '@/components/ui/card'
import SquareCardInput from '@/components/admin/SquareCardInput'
import Badge from '@/components/ui/badge'
import Button from '@/components/ui/button'
import Input from '@/components/ui/input'
import { toast } from 'sonner'
import { useSearchParams } from 'next/navigation'
import { buildSquarePosUrl, detectSquarePosPlatform, encodePosState } from '@/lib/squarePos'

function todayIso() {
  return format(new Date(), 'yyyy-MM-dd')
}

function money(cents: number) {
  return `$${(cents / 100).toFixed(2)}`
}

const STATUS_BADGE: Record<VisitListItem['displayStatus'], { label: string; variant: any }> = {
  Pending:   { label: 'Pending',    variant: 'warning' },
  Confirmed: { label: 'Confirmed',  variant: 'yoga' },
  InSession: { label: 'In session', variant: 'sound' },
  Paid:      { label: 'Paid',       variant: 'success' },
  NoShow:    { label: 'No-show',    variant: 'danger' },
}

export default function CheckInOutPage() {
  return (
    <Suspense fallback={null}>
      <CheckInOutPageInner />
    </Suspense>
  )
}

function CheckInOutPageInner() {
  const searchParams = useSearchParams()
  const [date, setDate] = useState(() => searchParams.get('date') || todayIso())
  const [selectedVisitId, setSelectedVisitId] = useState<string | null>(() => searchParams.get('visit'))
  const [showWalkIn, setShowWalkIn] = useState(false)
  const qc = useQueryClient()

  const { data: visits, isLoading } = useQuery({
    queryKey: ['check-in-visits', date],
    queryFn: async () => {
      const res = await checkInApi.getVisits(date)
      return res.data?.data ?? []
    },
    refetchInterval: 20000,
  })

  const selected = useMemo(() => visits?.find(v => v.visitId === selectedVisitId) ?? null, [visits, selectedVisitId])

  const sorted = useMemo(() => {
    if (!visits) return []
    return [...visits].sort((a, b) => {
      const ta = a.requestedStartAt ? new Date(a.requestedStartAt).getTime() : 0
      const tb = b.requestedStartAt ? new Date(b.requestedStartAt).getTime() : 0
      return ta - tb
    })
  }, [visits])

  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['check-in-visits'] })
    qc.invalidateQueries({ queryKey: ['check-in-visit-detail'] })
    qc.invalidateQueries({ queryKey: ['dashboard-stats'] })
  }

  return (
    <div className="h-full flex flex-col lg:flex-row">
      {/* ── List ── */}
      <div className={clsx('flex-col w-full lg:w-[420px] lg:border-r border-sacred-100 bg-white', selectedVisitId ? 'hidden lg:flex' : 'flex')}>
        <div className="p-5 border-b border-sacred-100 flex items-center justify-between gap-3">
          <div>
            <h1 className="font-heading text-xl text-sacred-900">Check In / Out</h1>
            <p className="text-xs text-sacred-500 mt-0.5">{format(new Date(date + 'T00:00:00'), 'EEEE, MMMM d')}</p>
          </div>
          <div className="flex items-center gap-2">
            <input
              type="date"
              value={date}
              onChange={e => setDate(e.target.value)}
              className="rounded-lg border border-sacred-200 px-2 py-1.5 text-xs text-sacred-700"
            />
            <Button size="sm" onClick={() => setShowWalkIn(true)}>
              <Plus size={14} /> Walk-in
            </Button>
          </div>
        </div>

        <div className="flex-1 overflow-y-auto">
          {isLoading ? (
            <div className="p-5 space-y-3">
              {[...Array(4)].map((_, i) => <div key={i} className="h-16 bg-sacred-100 rounded-xl animate-pulse" />)}
            </div>
          ) : sorted.length === 0 ? (
            <div className="p-8 text-center text-sm text-sacred-500">No private sessions scheduled for this day.</div>
          ) : (
            sorted.map(v => {
              const badge = STATUS_BADGE[v.displayStatus]
              const active = v.visitId === selectedVisitId
              return (
                <button
                  key={v.visitId}
                  onClick={() => setSelectedVisitId(v.visitId)}
                  className={clsx(
                    'w-full text-left px-5 py-4 border-b border-sacred-50 flex items-center gap-3 transition-colors',
                    active ? 'bg-yoga-50' : 'hover:bg-sacred-50'
                  )}
                >
                  <div className="w-14 shrink-0 text-xs font-medium text-sacred-500">
                    {v.requestedStartAt ? format(new Date(v.requestedStartAt), 'h:mm a') : '—'}
                  </div>
                  <div className="flex-1 min-w-0">
                    <p className="text-sm font-medium text-sacred-900 truncate">{v.customerName}</p>
                    <p className="text-xs text-sacred-500 truncate">{v.serviceName}</p>
                  </div>
                  <div className="text-right shrink-0">
                    <Badge variant={badge.variant} size="sm">{badge.label}</Badge>
                    <p className="text-xs text-sacred-500 mt-1">{v.amountDue > 0 ? `$${v.amountDue.toFixed(0)}` : 'Free'}</p>
                  </div>
                  <ChevronRight size={16} className="text-sacred-300 shrink-0 hidden lg:block" />
                </button>
              )
            })
          )}
        </div>
      </div>

      {/* ── Detail ── */}
      <div className={clsx('flex-1 bg-sacred-50', selectedVisitId ? 'flex flex-col' : 'hidden lg:flex lg:flex-col')}>
        {selected ? (
          <VisitDetailPanel
            key={selected.visitId}
            visitId={selected.visitId}
            onClose={() => setSelectedVisitId(null)}
            onChanged={invalidate}
          />
        ) : (
          <div className="flex-1 hidden lg:flex items-center justify-center text-sm text-sacred-400">
            Select a session to check in, check out, or take payment.
          </div>
        )}
      </div>

      {showWalkIn && (
        <WalkInModal
          date={date}
          onClose={() => setShowWalkIn(false)}
          onCreated={(visitId) => { setShowWalkIn(false); invalidate(); setSelectedVisitId(visitId) }}
        />
      )}
    </div>
  )
}

// ── Detail panel ────────────────────────────────────────────────────────────

function VisitDetailPanel({ visitId, onClose, onChanged }: { visitId: string; onClose: () => void; onChanged: () => void }) {
  const qc = useQueryClient()
  const { data: visit, isLoading } = useQuery({
    queryKey: ['check-in-visit-detail', visitId],
    queryFn: async () => {
      const res = await checkInApi.getVisit(visitId)
      return res.data?.data ?? null
    },
    refetchInterval: (q) => {
      const attempt = (q.state.data as VisitDetail | null)?.checkout?.activeAttempt
      return attempt && (attempt.status === 'Created' || attempt.status === 'Pending' || attempt.status === 'Unknown') ? 2500 : false
    },
  })

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['check-in-visit-detail', visitId] })
    onChanged()
  }

  const simpleAction = useMutation({
    mutationFn: (fn: () => Promise<any>) => fn(),
    onSuccess: refresh,
    onError: (e: any) => toast.error(e?.response?.data?.message ?? 'Something went wrong'),
  })

  if (isLoading || !visit) {
    return <div className="flex-1 flex items-center justify-center"><Loader2 className="animate-spin text-sacred-400" /></div>
  }

  return (
    <div className="flex-1 flex flex-col overflow-y-auto">
      <div className="p-5 border-b border-sacred-100 bg-white flex items-start justify-between gap-3">
        <div>
          <button onClick={onClose} className="lg:hidden text-xs text-sacred-500 mb-2 flex items-center gap-1">
            <ChevronRight size={14} className="rotate-180" /> Back to list
          </button>
          <h2 className="font-heading text-lg text-sacred-900">{visit.customerName}</h2>
          <p className="text-sm text-sacred-500">{visit.serviceName}</p>
          {visit.requestedStartAt && (
            <p className="text-xs text-sacred-400 mt-0.5">{format(new Date(visit.requestedStartAt), 'h:mm a, EEEE MMM d')}</p>
          )}
        </div>
        <button onClick={onClose} className="hidden lg:block text-sacred-400 hover:text-sacred-600">
          <X size={18} />
        </button>
      </div>

      <div className="p-5 flex-1">
        <Card padding="lg" className="max-w-xl">
          <VisitPanelBody visit={visit} onAction={(fn) => simpleAction.mutate(fn)} busy={simpleAction.isPending} onChanged={refresh} />
        </Card>
      </div>
    </div>
  )
}

function VisitPanelBody({ visit, onAction, busy, onChanged }: {
  visit: VisitDetail
  onAction: (fn: () => Promise<any>) => void
  busy: boolean
  onChanged: () => void
}) {
  const status = visit.displayStatus

  if (status === 'NoShow') {
    return (
      <>
        <p className="text-sm text-sacred-600 mb-4">Nothing was charged.</p>
        <Button variant="outline" disabled={busy} onClick={() => onAction(() => checkInApi.undoNoShow(visit.visitId))}>
          <Undo2 size={16} /> Undo
        </Button>
      </>
    )
  }

  if (status === 'Paid') {
    const attempt = visit.checkout?.attempts.find(a => a.status === 'Completed')
    return (
      <>
        <p className="text-sm text-sacred-600 mb-1">
          {money((attempt?.amountCents ?? 0) + (attempt?.tipCents ?? 0))} — {attempt ? methodLabel(attempt.method, attempt.otherType) : ''}
        </p>
        {attempt && attempt.tipCents > 0 && <p className="text-xs text-sacred-500 mb-4">Includes {money(attempt.tipCents)} tip</p>}
        <div className="flex gap-2 mt-4">
          <Button variant="outline" size="sm" disabled>Email receipt</Button>
          <a href="/admin/payments"><Button variant="secondary" size="sm">View in Payments</Button></a>
        </div>
      </>
    )
  }

  if (status === 'Pending') {
    return (
      <div className="flex gap-2">
        <Button disabled={busy} onClick={() => onAction(() => checkInApi.confirmAndCheckIn(visit.visitId))}>
          <Check size={16} /> Confirm and check in
        </Button>
        <Button variant="outline" disabled={busy} onClick={() => onAction(() => checkInApi.markNoShow(visit.visitId))}>
          <UserX size={16} /> Mark no-show
        </Button>
      </div>
    )
  }

  if (status === 'Confirmed') {
    return (
      <div className="flex gap-2">
        <Button disabled={busy} onClick={() => onAction(() => checkInApi.checkIn(visit.visitId))}>
          <Check size={16} /> Check in
        </Button>
        <Button variant="outline" disabled={busy} onClick={() => onAction(() => checkInApi.markNoShow(visit.visitId))}>
          <UserX size={16} /> Mark no-show
        </Button>
      </div>
    )
  }

  // InSession — either no checkout yet, mid-checkout editing, or waiting on/declined a payment
  return <CheckoutFlow visit={visit} onUndo={() => onAction(() => checkInApi.undoCheckIn(visit.visitId))} busy={busy} onChanged={onChanged} />
}

function methodLabel(method: PaymentMethod, otherType?: OtherPaymentType | null) {
  switch (method) {
    case 'TapOnPhone': return 'Tap on phone'
    case 'TypedCard': return 'Card'
    case 'Cash': return 'Cash'
    case 'Terminal': return 'Terminal'
    case 'Other': return otherType ?? 'Other'
    default: return method
  }
}

// ── Checkout / Pay flow ───────────────────────────────────────────────────

function CheckoutFlow({ visit, onUndo, busy, onChanged }: {
  visit: VisitDetail; onUndo: () => void; busy: boolean; onChanged: () => void
}) {
  const checkout = visit.checkout
  const activeAttempt = checkout?.activeAttempt
  const lastFailed = checkout?.attempts.find(a => a.status === 'Failed')

  const [items, setItems] = useState<{ description: string; amountCents: number }[]>(
    checkout?.lines.filter(l => l.kind === 'Item').map(l => ({ description: l.description, amountCents: l.amountCents })) ?? []
  )
  const [discounts, setDiscounts] = useState<{ description: string; amountCents: number }[]>(
    checkout?.lines.filter(l => l.kind === 'Discount').map(l => ({ description: l.description, amountCents: l.amountCents })) ?? []
  )
  const [stage, setStage] = useState<'edit' | 'pay'>('edit')

  const qc = useQueryClient()
  const save = useMutation({
    mutationFn: () => checkInApi.saveCheckout(visit.visitId, { items, discounts }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['check-in-visit-detail', visit.visitId] }); onChanged(); setStage('pay') },
    onError: (e: any) => toast.error(e?.response?.data?.message ?? 'Could not save checkout'),
  })

  if (activeAttempt) {
    return (
      <div>
        <p className="text-sm font-medium text-sacred-900 mb-1">{money(activeAttempt.amountCents + activeAttempt.tipCents)} due</p>
        <p className="text-sm text-sacred-600 mb-4">Waiting for the tap…</p>
        <Button
          variant="outline"
          onClick={async () => { await checkInApi.cancelAttempt(activeAttempt.id); qc.invalidateQueries({ queryKey: ['check-in-visit-detail', visit.visitId] }) }}
        >
          Cancel payment
        </Button>
      </div>
    )
  }

  if (lastFailed && stage === 'edit') {
    return (
      <div>
        <p className="text-sm text-red-600 font-medium mb-1">Card declined. Nothing was charged.</p>
        <div className="flex gap-2 mt-3">
          <Button onClick={() => setStage('pay')}>Try tap again</Button>
          <Button variant="outline" onClick={() => setStage('pay')}>Pay another way</Button>
        </div>
      </div>
    )
  }

  if (stage === 'pay' && checkout) {
    return <PayPanel visit={visit} checkout={checkout} onBack={() => setStage('edit')} onChanged={onChanged} />
  }

  // Edit stage: service line prefilled, add items/discounts
  const subtotal = (checkout?.lines.filter(l => l.kind !== 'Discount').reduce((s, l) => s + l.amountCents, 0) ?? Math.round(visit.amountDue * 100))
    + items.reduce((s, i) => s + i.amountCents, 0)
  const discountTotal = discounts.reduce((s, d) => s + d.amountCents, 0)
  const total = Math.max(0, subtotal - discountTotal)

  return (
    <div>
      <div className="space-y-2 mb-4">
        <LineRow label={visit.serviceName} amountCents={Math.round(visit.amountDue * 100)} />
        {items.map((it, i) => (
          <LineRow key={`item-${i}`} label={it.description} amountCents={it.amountCents} onRemove={() => setItems(items.filter((_, idx) => idx !== i))} />
        ))}
        {discounts.map((d, i) => (
          <LineRow key={`disc-${i}`} label={d.description} amountCents={-d.amountCents} onRemove={() => setDiscounts(discounts.filter((_, idx) => idx !== i))} />
        ))}
      </div>

      <div className="flex gap-2 mb-4">
        <AddLineButton label="Add item" onAdd={(desc, cents) => setItems([...items, { description: desc, amountCents: cents }])} />
        <AddLineButton label="Add discount" onAdd={(desc, cents) => setDiscounts([...discounts, { description: desc, amountCents: cents }])} />
      </div>

      <div className="border-t border-sacred-100 pt-3 flex items-center justify-between">
        <span className="text-sm font-medium text-sacred-700">Total</span>
        <span className="text-lg font-heading text-sacred-900">{money(total)}</span>
      </div>

      <div className="flex gap-2 mt-4">
        <Button disabled={save.isPending} onClick={() => save.mutate()}>
          {total <= 0 ? 'Close out' : 'Continue to payment'}
        </Button>
        <Button variant="outline" disabled={busy} onClick={onUndo}>
          <Undo2 size={16} /> Undo check-in
        </Button>
      </div>
    </div>
  )
}

function LineRow({ label, amountCents, onRemove }: { label: string; amountCents: number; onRemove?: () => void }) {
  return (
    <div className="flex items-center justify-between text-sm">
      <span className="text-sacred-700">{label}</span>
      <div className="flex items-center gap-2">
        <span className={clsx('font-medium', amountCents < 0 ? 'text-green-600' : 'text-sacred-900')}>
          {amountCents < 0 ? `-${money(-amountCents)}` : money(amountCents)}
        </span>
        {onRemove && <button onClick={onRemove} className="text-sacred-400 hover:text-red-500"><Minus size={14} /></button>}
      </div>
    </div>
  )
}

function AddLineButton({ label, onAdd }: { label: string; onAdd: (description: string, amountCents: number) => void }) {
  const [open, setOpen] = useState(false)
  const [desc, setDesc] = useState('')
  const [amount, setAmount] = useState('')

  if (!open) {
    return <Button variant="outline" size="sm" onClick={() => setOpen(true)}><Plus size={14} /> {label}</Button>
  }

  return (
    <div className="flex items-center gap-1.5">
      <input placeholder="Description" value={desc} onChange={e => setDesc(e.target.value)} className="rounded-lg border border-sacred-200 px-2 py-1.5 text-xs w-28" />
      <input placeholder="$" value={amount} onChange={e => setAmount(e.target.value)} className="rounded-lg border border-sacred-200 px-2 py-1.5 text-xs w-16" />
      <button
        className="text-yoga-700"
        onClick={() => {
          const cents = Math.round(parseFloat(amount) * 100)
          if (!desc.trim() || !cents || cents <= 0) return
          onAdd(desc.trim(), cents)
          setDesc(''); setAmount(''); setOpen(false)
        }}
      >
        <Check size={16} />
      </button>
      <button className="text-sacred-400" onClick={() => setOpen(false)}><X size={16} /></button>
    </div>
  )
}

// ── Payment method + tip selection ─────────────────────────────────────────

function PayPanel({ visit, checkout, onBack, onChanged }: {
  visit: VisitDetail; checkout: NonNullable<VisitDetail['checkout']>; onBack: () => void; onChanged: () => void
}) {
  const [tipPercent, setTipPercent] = useState<number | null>(null)
  const [method, setMethod] = useState<PaymentMethod>('TapOnPhone')
  const [otherType, setOtherType] = useState<OtherPaymentType>('Zelle')
  const [cashReceived, setCashReceived] = useState('')
  const [cardTokenizer, setCardTokenizer] = useState<(() => Promise<{ token?: string; error?: string }>) | null>(null)
  const [launchingPos, setLaunchingPos] = useState(false)
  const qc = useQueryClient()

  const tipCents = tipPercent ? Math.round(checkout.totalBeforeTipCents * tipPercent / 100) : 0
  const totalDue = checkout.totalBeforeTipCents + tipCents
  const posPlatform = useMemo(() => detectSquarePosPlatform(), [])

  const pay = useMutation({
    mutationFn: async () => {
      let cardToken: string | undefined
      if (method === 'TypedCard') {
        if (!cardTokenizer) throw new Error('Card entry isn\u2019t ready yet')
        const result = await cardTokenizer()
        if (!result.token) throw new Error(result.error ?? 'Could not read the card')
        cardToken = result.token
      }
      return checkInApi.pay(checkout.id, {
        method, tipPercent, cardToken,
        otherType: method === 'Other' ? otherType : undefined,
        cashReceivedCents: method === 'Cash' && cashReceived ? Math.round(parseFloat(cashReceived) * 100) : undefined,
      })
    },
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['check-in-visit-detail', visit.visitId] })
      onChanged()
      if (method === 'TapOnPhone') {
        const attempt = res.data?.data
        if (attempt) launchSquarePos(attempt.id, attempt.amountCents + attempt.tipCents)
      }
    },
    onError: (e: any) => toast.error(e?.response?.data?.message ?? e?.message ?? 'Payment failed'),
  })

  function launchSquarePos(attemptId: string, amountCents: number) {
    const appId = process.env.NEXT_PUBLIC_SQUARE_APPLICATION_ID
    const locationId = process.env.NEXT_PUBLIC_SQUARE_LOCATION_ID
    if (!appId || !locationId || posPlatform === 'unsupported') {
      toast.error('Tap on phone isn\u2019t set up on this device yet.')
      return
    }
    setLaunchingPos(true)
    const visitDate = visit.requestedStartAt ? visit.requestedStartAt.slice(0, 10) : todayIso()
    const state = encodePosState(attemptId, visit.visitId, visitDate)
    const callbackUrl = `${window.location.origin}/admin/check-in/pos-callback`
    const note = `Sacred Vibes \u2014 ${visit.serviceName} \u2014 ${visit.customerName}`
    const url = buildSquarePosUrl({ platform: posPlatform, amountCents, appId, locationId, callbackUrl, state, note })
    if (posPlatform === 'ios') {
      window.location.href = url
    } else {
      window.open(url, '_self')
    }
  }

  const changeDue = method === 'Cash' && cashReceived
    ? Math.max(0, Math.round(parseFloat(cashReceived) * 100) - totalDue)
    : null
  const cashTooLow = method === 'Cash' && cashReceived && Math.round(parseFloat(cashReceived) * 100) < totalDue

  return (
    <div>
      <p className="text-sm font-medium text-sacred-900 mb-3">{money(checkout.totalBeforeTipCents)} due</p>

      <div className="mb-4">
        <p className="text-xs font-medium text-sacred-500 uppercase tracking-wide mb-2">Tip</p>
        <div className="flex gap-2">
          {[null, 15, 20, 25].map(pct => (
            <button
              key={pct ?? 'none'}
              onClick={() => setTipPercent(pct)}
              className={clsx(
                'px-3 py-1.5 rounded-lg text-xs font-medium border',
                tipPercent === pct ? 'bg-yoga-700 border-yoga-700 text-white' : 'border-sacred-200 text-sacred-600 hover:bg-sacred-50'
              )}
            >
              {pct === null ? 'None' : `${pct}%`}
            </button>
          ))}
        </div>
      </div>

      <div className="mb-4">
        <p className="text-xs font-medium text-sacred-500 uppercase tracking-wide mb-2">Payment method</p>
        <div className="grid grid-cols-2 gap-2">
          <MethodButton icon={Smartphone} label="Tap on phone" active={method === 'TapOnPhone'} onClick={() => setMethod('TapOnPhone')} />
          <MethodButton icon={CreditCard} label="Type in card" active={method === 'TypedCard'} onClick={() => setMethod('TypedCard')} />
          <MethodButton icon={Banknote} label="Cash" active={method === 'Cash'} onClick={() => setMethod('Cash')} />
          <MethodButton icon={MoreHorizontal} label="Other" active={method === 'Other'} onClick={() => setMethod('Other')} />
        </div>
      </div>

      {method === 'TapOnPhone' && (
        <div className="mb-4 rounded-xl bg-sacred-100 p-4 text-sm text-sacred-600 flex items-center gap-3">
          <QrCode size={28} className="text-sacred-400 shrink-0" />
          {posPlatform === 'unsupported'
            ? 'This only works from her phone\u2019s own browser.'
            : 'Opens Square POS on this phone with the amount ready \u2014 she taps the customer\u2019s card or phone, then it comes back here.'}
        </div>
      )}

      {method === 'TypedCard' && (
        <div className="mb-4 rounded-xl border border-sacred-200 p-4">
          <SquareCardInput onReady={(fn) => setCardTokenizer(() => fn)} />
        </div>
      )}

      {method === 'Other' && (
        <div className="mb-4 flex gap-2">
          {(['Zelle', 'CashApp', 'Check'] as OtherPaymentType[]).map(t => (
            <button
              key={t}
              onClick={() => setOtherType(t)}
              className={clsx(
                'px-3 py-1.5 rounded-lg text-xs font-medium border',
                otherType === t ? 'bg-yoga-700 border-yoga-700 text-white' : 'border-sacred-200 text-sacred-600'
              )}
            >
              {t}
            </button>
          ))}
        </div>
      )}

      {method === 'Cash' && (
        <div className="mb-4">
          <Input
            label="Cash received (optional)"
            placeholder={(totalDue / 100).toFixed(2)}
            value={cashReceived}
            onChange={e => setCashReceived(e.target.value)}
            hint={changeDue !== null && changeDue > 0 ? `Change due: ${money(changeDue)}` : undefined}
            error={cashTooLow ? 'Cash received is less than the total due' : undefined}
          />
        </div>
      )}

      <div className="flex items-center justify-between border-t border-sacred-100 pt-3 mb-4">
        <span className="text-sm font-medium text-sacred-700">Total {tipCents > 0 ? '(incl. tip)' : ''}</span>
        <span className="text-lg font-heading text-sacred-900">{money(totalDue)}</span>
      </div>

      <div className="flex gap-2">
        <Button
          disabled={
            pay.isPending || launchingPos ||
            (method === 'TapOnPhone' && posPlatform === 'unsupported') ||
            (method === 'TypedCard' && !cardTokenizer) || !!cashTooLow
          }
          onClick={() => pay.mutate()}
          isLoading={pay.isPending || launchingPos}
        >
          {method === 'Cash' ? `Mark ${money(totalDue)} paid in cash`
            : method === 'TapOnPhone' ? `Open Square POS for ${money(totalDue)}`
            : 'Pay'}
        </Button>
        <Button variant="outline" onClick={onBack}>Back</Button>
      </div>
    </div>
  )
}

function MethodButton({ icon: Icon, label, active, onClick }: { icon: React.ElementType; label: string; active: boolean; onClick: () => void }) {
  return (
    <button
      onClick={onClick}
      className={clsx(
        'flex items-center gap-2 px-3 py-2.5 rounded-xl border text-sm font-medium transition-colors',
        active ? 'bg-yoga-700 border-yoga-700 text-white' : 'border-sacred-200 text-sacred-700 hover:bg-sacred-50'
      )}
    >
      <Icon size={16} /> {label}
    </button>
  )
}

// ── Walk-in modal ───────────────────────────────────────────────────────────

function WalkInModal({ date, onClose, onCreated }: { date: string; onClose: () => void; onCreated: (visitId: string) => void }) {
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [phone, setPhone] = useState('')
  const [serviceId, setServiceId] = useState('')

  const { data: services } = useQuery({
    queryKey: ['private-services-for-walkin'],
    queryFn: async () => {
      const res = await servicesApi.getServices()
      return (res.data?.data ?? []).filter(s => s.experienceType === 'Private')
    },
  })

  const create = useMutation({
    mutationFn: () => checkInApi.addWalkIn({ customerName: name, customerEmail: email || undefined, customerPhone: phone || undefined, serviceOfferingId: serviceId }),
    onSuccess: (res) => { const v = res.data?.data; if (v) onCreated(v.visitId) },
    onError: (e: any) => toast.error(e?.response?.data?.message ?? 'Could not add walk-in'),
  })

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4">
      <div className="bg-white rounded-2xl w-full max-w-md shadow-2xl">
        <div className="px-6 py-4 border-b border-sacred-100 flex items-center justify-between">
          <h2 className="text-lg font-semibold text-sacred-900">Add walk-in</h2>
          <button onClick={onClose} className="text-sacred-400 hover:text-sacred-600"><X size={18} /></button>
        </div>
        <div className="p-6 space-y-4">
          <Input label="Client name" value={name} onChange={e => setName(e.target.value)} fullWidth />
          <Input label="Email (optional)" value={email} onChange={e => setEmail(e.target.value)} fullWidth />
          <Input label="Phone (optional)" value={phone} onChange={e => setPhone(e.target.value)} fullWidth />
          <div>
            <label className="text-sm font-medium text-sacred-700">Service</label>
            <select
              value={serviceId}
              onChange={e => setServiceId(e.target.value)}
              className="mt-1.5 w-full rounded-xl border border-sacred-200 px-4 py-2.5 text-sm"
            >
              <option value="">Select a service…</option>
              {services?.map(s => <option key={s.id} value={s.id}>{s.name} — ${s.price?.toFixed(0) ?? '0'}</option>)}
            </select>
          </div>
        </div>
        <div className="px-6 py-4 border-t border-sacred-100 flex gap-2 justify-end">
          <Button variant="outline" onClick={onClose}>Cancel</Button>
          <Button disabled={!name.trim() || !serviceId || create.isPending} onClick={() => create.mutate()}>
            Add and check in
          </Button>
        </div>
      </div>
    </div>
  )
}
