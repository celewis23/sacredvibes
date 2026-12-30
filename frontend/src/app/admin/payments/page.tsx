'use client'

import { useMemo, useState } from 'react'
import { useQuery, useQueryClient, useMutation } from '@tanstack/react-query'
import { checkInApi } from '@/lib/api'
import type { PaymentsRow, PaymentMethod, OtherPaymentType } from '@/types'
import { format } from 'date-fns'
import { Download, X, RotateCcw, Settings } from 'lucide-react'
import Link from 'next/link'
import { clsx } from 'clsx'
import Card from '@/components/ui/card'
import Badge from '@/components/ui/badge'
import Button from '@/components/ui/button'
import Input from '@/components/ui/input'
import { toast } from 'sonner'

function todayIso() { return format(new Date(), 'yyyy-MM-dd') }
function money(cents: number) { return `$${(cents / 100).toFixed(2)}` }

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

export default function PaymentsPage() {
  const [date, setDate] = useState(todayIso())
  const [refundTarget, setRefundTarget] = useState<PaymentsRow | null>(null)
  const qc = useQueryClient()

  const { data: rows, isLoading } = useQuery({
    queryKey: ['payments', date],
    queryFn: async () => {
      const res = await checkInApi.getPayments(date)
      return res.data?.data ?? []
    },
  })

  const summary = useMemo(() => {
    const totals: Record<string, { count: number; totalCents: number; tipCents: number; refundedCents: number }> = {}
    let cardBeforeFeesCents = 0
    for (const r of rows ?? []) {
      const key = r.method === 'Other' ? (r.otherType ?? 'Other') : r.method
      totals[key] ??= { count: 0, totalCents: 0, tipCents: 0, refundedCents: 0 }
      totals[key].count++
      totals[key].totalCents += r.totalCents
      totals[key].tipCents += r.tipCents
      totals[key].refundedCents += r.refundedCents
      if (r.method === 'TypedCard' || r.method === 'TapOnPhone' || r.method === 'Terminal') cardBeforeFeesCents += r.totalCents
    }
    const grandTotal = (rows ?? []).reduce((s, r) => s + r.totalCents, 0)
    const grandRefunded = (rows ?? []).reduce((s, r) => s + r.refundedCents, 0)
    return { byMethod: totals, cardBeforeFeesCents, grandTotal, grandRefunded }
  }, [rows])

  const exportCsv = useMutation({
    mutationFn: () => checkInApi.exportPayments(date),
    onSuccess: (res) => {
      const url = URL.createObjectURL(res.data as Blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `payments-${date}.csv`
      a.click()
      URL.revokeObjectURL(url)
    },
    onError: () => toast.error('Could not export payments'),
  })

  const refresh = () => qc.invalidateQueries({ queryKey: ['payments', date] })

  return (
    <div className="p-6 lg:p-8 space-y-6">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <h1 className="font-heading text-display-sm text-sacred-900">Payments</h1>
          <p className="text-sm text-sacred-500 mt-1">{format(new Date(date + 'T00:00:00'), 'EEEE, MMMM d, yyyy')}</p>
        </div>
        <div className="flex items-center gap-2">
          <input
            type="date"
            value={date}
            onChange={e => setDate(e.target.value)}
            className="rounded-lg border border-sacred-200 px-3 py-2 text-sm text-sacred-700"
          />
          <Button variant="outline" size="sm" disabled={exportCsv.isPending} onClick={() => exportCsv.mutate()}>
            <Download size={14} /> Export CSV
          </Button>
          <Link href="/admin/check-in/square-setup">
            <Button variant="ghost" size="sm"><Settings size={14} /> Square setup</Button>
          </Link>
        </div>
      </div>

      {/* End-of-day summary */}
      <Card padding="lg">
        <h2 className="font-heading text-lg text-sacred-900 mb-4">End of day</h2>
        <div className="grid grid-cols-2 sm:grid-cols-4 gap-4 mb-4">
          {Object.entries(summary.byMethod).map(([key, t]) => (
            <div key={key}>
              <p className="text-xs text-sacred-500 uppercase tracking-wide">{key}</p>
              <p className="text-xl font-heading text-sacred-900">{money(t.totalCents)}</p>
              <p className="text-xs text-sacred-400">{t.count} payment{t.count === 1 ? '' : 's'}</p>
            </div>
          ))}
        </div>
        <div className="border-t border-sacred-100 pt-4 flex flex-wrap gap-6">
          <div>
            <p className="text-xs text-sacred-500 uppercase tracking-wide">Card total (before Square fees)</p>
            <p className="text-lg font-medium text-sacred-900">{money(summary.cardBeforeFeesCents)}</p>
          </div>
          <div>
            <p className="text-xs text-sacred-500 uppercase tracking-wide">Refunds</p>
            <p className="text-lg font-medium text-red-600">{money(summary.grandRefunded)}</p>
          </div>
          <div>
            <p className="text-xs text-sacred-500 uppercase tracking-wide">Total collected</p>
            <p className="text-lg font-medium text-sacred-900">{money(summary.grandTotal)}</p>
          </div>
        </div>
      </Card>

      {/* Table */}
      <Card padding="none">
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-sacred-100 text-left text-xs text-sacred-500 uppercase tracking-wide">
                <th className="px-5 py-3">Time</th>
                <th className="px-5 py-3">Client</th>
                <th className="px-5 py-3">Service</th>
                <th className="px-5 py-3">Method</th>
                <th className="px-5 py-3">Tip</th>
                <th className="px-5 py-3">Total</th>
                <th className="px-5 py-3">Status</th>
                <th className="px-5 py-3"></th>
              </tr>
            </thead>
            <tbody>
              {isLoading ? (
                <tr><td colSpan={8} className="px-5 py-8 text-center text-sacred-400">Loading…</td></tr>
              ) : !rows?.length ? (
                <tr><td colSpan={8} className="px-5 py-8 text-center text-sacred-400">No payments on this day.</td></tr>
              ) : rows.map(r => {
                const fullyRefunded = r.refundedCents >= r.totalCents && r.refundedCents > 0
                const partiallyRefunded = r.refundedCents > 0 && !fullyRefunded
                return (
                  <tr key={r.paymentAttemptId} className="border-b border-sacred-50">
                    <td className="px-5 py-3 text-sacred-600">{format(new Date(r.completedAt), 'h:mm a')}</td>
                    <td className="px-5 py-3 font-medium text-sacred-900">{r.customerName}</td>
                    <td className="px-5 py-3 text-sacred-600">{r.serviceName}</td>
                    <td className="px-5 py-3 text-sacred-600">{methodLabel(r.method, r.otherType)}</td>
                    <td className="px-5 py-3 text-sacred-600">{r.tipCents > 0 ? money(r.tipCents) : '—'}</td>
                    <td className="px-5 py-3 font-medium text-sacred-900">{money(r.totalCents)}</td>
                    <td className="px-5 py-3">
                      {fullyRefunded ? <Badge variant="danger">Refunded</Badge>
                        : partiallyRefunded ? <Badge variant="warning">Partial refund</Badge>
                        : <Badge variant="success">Paid</Badge>}
                    </td>
                    <td className="px-5 py-3 text-right">
                      {!fullyRefunded && (
                        <button onClick={() => setRefundTarget(r)} className="text-xs text-yoga-700 hover:text-yoga-900 flex items-center gap-1">
                          <RotateCcw size={12} /> Refund
                        </button>
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </Card>

      {refundTarget && (
        <RefundModal row={refundTarget} onClose={() => setRefundTarget(null)} onDone={() => { setRefundTarget(null); refresh() }} />
      )}
    </div>
  )
}

function RefundModal({ row, onClose, onDone }: { row: PaymentsRow; onClose: () => void; onDone: () => void }) {
  const maxRefundable = row.totalCents - row.refundedCents
  const [amount, setAmount] = useState((maxRefundable / 100).toFixed(2))
  const [reason, setReason] = useState('')

  const refund = useMutation({
    mutationFn: () => checkInApi.refund(row.paymentAttemptId, { amountCents: Math.round(parseFloat(amount) * 100), reason: reason || undefined }),
    onSuccess: () => { toast.success('Refund issued'); onDone() },
    onError: (e: any) => toast.error(e?.response?.data?.message ?? 'Refund failed'),
  })

  const cents = Math.round(parseFloat(amount || '0') * 100)
  const invalid = !amount || cents <= 0 || cents > maxRefundable

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4">
      <div className="bg-white rounded-2xl w-full max-w-sm shadow-2xl">
        <div className="px-6 py-4 border-b border-sacred-100 flex items-center justify-between">
          <h2 className="text-lg font-semibold text-sacred-900">Refund {row.customerName}</h2>
          <button onClick={onClose} className="text-sacred-400 hover:text-sacred-600"><X size={18} /></button>
        </div>
        <div className="p-6 space-y-4">
          <Input
            label={`Amount (up to ${money(maxRefundable)})`}
            value={amount}
            onChange={e => setAmount(e.target.value)}
            fullWidth
            error={invalid ? 'Enter an amount up to what was paid' : undefined}
          />
          <Input label="Reason (optional)" value={reason} onChange={e => setReason(e.target.value)} fullWidth />
          {(row.method === 'Cash' || row.method === 'Other') && (
            <p className="text-xs text-sacred-500">This hands the money back directly — nothing is sent through Square.</p>
          )}
        </div>
        <div className="px-6 py-4 border-t border-sacred-100 flex gap-2 justify-end">
          <Button variant="outline" onClick={onClose}>Cancel</Button>
          <Button variant="danger" disabled={invalid || refund.isPending} onClick={() => refund.mutate()}>Issue refund</Button>
        </div>
      </div>
    </div>
  )
}
