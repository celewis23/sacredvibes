'use client'

import { useState, useEffect } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { checkInApi } from '@/lib/api'
import { CheckCircle2, XCircle, Smartphone } from 'lucide-react'
import Card from '@/components/ui/card'
import Badge from '@/components/ui/badge'
import { toast } from 'sonner'

function Toggle({ checked, onChange, disabled }: { checked: boolean; onChange: (v: boolean) => void; disabled?: boolean }) {
  return (
    <button
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={`relative w-10 h-6 rounded-full transition-colors shrink-0 ${checked ? 'bg-yoga-700' : 'bg-sacred-200'} disabled:opacity-50`}
    >
      <span className={`absolute top-0.5 left-0.5 w-5 h-5 rounded-full bg-white shadow transition-transform ${checked ? 'translate-x-4' : ''}`} />
    </button>
  )
}

export default function SquareSetupPage() {
  const qc = useQueryClient()
  const { data: settings, isLoading } = useQuery({
    queryKey: ['square-check-in-settings'],
    queryFn: async () => (await checkInApi.getSquareSettings()).data?.data ?? null,
  })

  const [local, setLocal] = useState(settings)
  useEffect(() => setLocal(settings), [settings])

  const save = useMutation({
    mutationFn: (data: NonNullable<typeof local>) => checkInApi.updateSquareSettings({
      tapOnPhoneEnabled: data.tapOnPhoneEnabled,
      typedCardEnabled: data.typedCardEnabled,
      cashEnabled: data.cashEnabled,
      otherEnabled: data.otherEnabled,
      terminalEnabled: data.terminalEnabled,
      tipPromptEnabled: data.tipPromptEnabled,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['square-check-in-settings'] }); toast.success('Saved') },
    onError: () => toast.error('Could not save settings'),
  })

  if (isLoading || !local) {
    return <div className="p-6 lg:p-8"><div className="h-40 bg-sacred-100 rounded-2xl animate-pulse" /></div>
  }

  const update = (patch: Partial<typeof local>) => {
    const next = { ...local, ...patch }
    setLocal(next)
    save.mutate(next)
  }

  return (
    <div className="p-6 lg:p-8 space-y-6 max-w-2xl">
      <div>
        <h1 className="font-heading text-display-sm text-sacred-900">Square Setup</h1>
        <p className="text-sm text-sacred-500 mt-1">Connection and payment options for Check In / Out.</p>
      </div>

      <Card padding="lg">
        <div className="flex items-center justify-between">
          <div>
            <p className="text-sm font-medium text-sacred-900">Connection</p>
            <p className="text-xs text-sacred-500 mt-0.5">{local.locationName ?? 'Not connected'}</p>
          </div>
          {local.connected ? (
            <Badge variant="success"><CheckCircle2 size={12} /> Connected</Badge>
          ) : (
            <Badge variant="danger"><XCircle size={12} /> Not connected</Badge>
          )}
        </div>
      </Card>

      <Card padding="lg">
        <h2 className="font-heading text-lg text-sacred-900 mb-1">Tap on phone</h2>
        <p className="text-sm text-sacred-500 mb-4 flex items-start gap-2">
          <Smartphone size={16} className="shrink-0 mt-0.5" />
          Open the Square Point of Sale app on your phone once to link it — this is still being finished and isn't available in Check In / Out yet.
        </p>
      </Card>

      <Card padding="lg">
        <h2 className="font-heading text-lg text-sacred-900 mb-4">Payment methods</h2>
        <div className="space-y-4">
          <Row label="Tap on phone" checked={local.tapOnPhoneEnabled} onChange={v => update({ tapOnPhoneEnabled: v })} />
          <Row label="Type in card" checked={local.typedCardEnabled} onChange={v => update({ typedCardEnabled: v })} />
          <Row label="Cash" checked={local.cashEnabled} onChange={v => update({ cashEnabled: v })} />
          <Row label="Other (Zelle, Cash App, Check)" checked={local.otherEnabled} onChange={v => update({ otherEnabled: v })} />
          <Row label="Terminal" checked={local.terminalEnabled} onChange={v => update({ terminalEnabled: v })} disabled={!local.terminalPaired} />
          <div className="border-t border-sacred-100 pt-4">
            <Row label="Ask for a tip at checkout" checked={local.tipPromptEnabled} onChange={v => update({ tipPromptEnabled: v })} />
          </div>
        </div>
      </Card>
    </div>
  )
}

function Row({ label, checked, onChange, disabled }: { label: string; checked: boolean; onChange: (v: boolean) => void; disabled?: boolean }) {
  return (
    <div className="flex items-center justify-between">
      <span className={`text-sm ${disabled ? 'text-sacred-400' : 'text-sacred-700'}`}>{label}{disabled ? ' (pair a Terminal first)' : ''}</span>
      <Toggle checked={checked} onChange={onChange} disabled={disabled} />
    </div>
  )
}
