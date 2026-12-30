'use client'

import { useEffect, useState } from 'react'
import { useSearchParams } from 'next/navigation'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Image as ImageIcon, Link2, Plus, Pencil, RefreshCw, Trash2, UploadCloud, X } from 'lucide-react'
import type { AxiosError } from 'axios'
import { offeringsApi, brandsApi, assetsApi } from '@/lib/api'
import type { ServiceOffering, Brand, SquareServiceCatalogSyncResult, Asset } from '@/types'

type PriceType = 'Fixed' | 'Variable' | 'Free' | 'Donation' | 'SlidingScale'

const PRICE_TYPES: PriceType[] = ['Fixed', 'Variable', 'Free', 'Donation', 'SlidingScale']
const BUILT_IN_CATEGORIES = [
  'Corporate Wellness',
  'Yoga Class',
  'Membership',
  'Private',
  'Massage',
  'Specialty',
  'Sound Healing',
]

function formatPrice(s: ServiceOffering): string {
  if (s.priceType === 'Free') return 'Free'
  if (s.priceType === 'Donation') return 'Donation'
  if (s.priceType === 'SlidingScale' && s.priceMin != null && s.priceMax != null) {
    const fmt = (n: number) => `$${n}`
    return `${fmt(s.priceMin)} – ${fmt(s.priceMax)}`
  }
  if (s.price != null) return `$${s.price}`
  return s.priceType
}

const emptyForm = {
  brandId: '',
  name: '',
  slug: '',
  shortDescription: '',
  description: '',
  category: '',
  priceType: 'Fixed' as PriceType,
  price: '',
  priceMin: '',
  priceMax: '',
  currency: 'USD',
  durationMinutes: '',
  location: '',
  isVirtual: false,
  isBookable: true,
  isActive: true,
  isAutoBook: false,
  experienceType: 'Group' as 'Group' | 'Private',
  featuredImageAssetId: '',
  sortOrder: '0',
  seoTitle: '',
  seoDescription: '',
}

type FormState = typeof emptyForm

export default function AdminServicesPage() {
  const qc = useQueryClient()
  const searchParams = useSearchParams()
  const [showModal, setShowModal] = useState(false)
  const [editing, setEditing] = useState<ServiceOffering | null>(null)
  const [form, setForm] = useState<FormState>(emptyForm)
  const [deleteConfirm, setDeleteConfirm] = useState<{ id: string; name: string; isSynced: boolean; deleteFromSquare: boolean } | null>(null)
  const [brandFilter, setBrandFilter] = useState('')
  const [squareAction, setSquareAction] = useState<string | null>(null)

  const { data: brands = [] } = useQuery({
    queryKey: ['admin-brands'],
    queryFn: () => brandsApi.getBrands().then(r => r.data.data ?? []),
  })

  const { data: services = [], isLoading } = useQuery({
    queryKey: ['admin-offerings-services', brandFilter],
    queryFn: () => offeringsApi.getServices({
      brandId: brandFilter || undefined,
      includeInactive: true,
    }).then(r => r.data.data ?? []),
  })

  const { data: mediaAssets = [] } = useQuery({
    queryKey: ['service-image-assets', showModal],
    enabled: showModal,
    queryFn: () => assetsApi.getAssets({ page: 1, pageSize: 60, assetType: 'Image' })
      .then(r => r.data.data?.items ?? []),
  })

  useEffect(() => {
    if (searchParams.get('new') === '1' && !showModal && !editing) {
      openCreate()
    }
  }, [searchParams, showModal, editing])

  const brandName = (id: string) => brands.find((b: Brand) => b.id === id)?.name ?? ''
  const selectedImage = mediaAssets.find((asset: Asset) => asset.id === form.featuredImageAssetId)
  const categoryOptions = Array.from(new Set(
    BUILT_IN_CATEGORIES.concat(services
      .map(s => s.category?.trim())
      .filter((category): category is string => !!category))
  )).sort((a, b) => a.localeCompare(b))

  function getErrorMessage(err: unknown, fallback: string) {
    const axiosError = err as AxiosError<{ errors?: string[]; message?: string; title?: string }>
    return axiosError.response?.data?.errors?.[0]
      ?? axiosError.response?.data?.message
      ?? axiosError.response?.data?.title
      ?? fallback
  }

  const saveMutation = useMutation({
    mutationFn: (data: unknown) => editing
      ? offeringsApi.updateService(editing.id, data)
      : offeringsApi.createService(data),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-offerings-services'] })
      toast.success(editing ? 'Service updated' : 'Service created')
      closeModal()
    },
    onError: (err) => toast.error(getErrorMessage(err, 'Failed to save service')),
  })

  const deleteMutation = useMutation({
    mutationFn: (data: { id: string; deleteFromSquare: boolean }) => offeringsApi.deleteService(data.id, data.deleteFromSquare),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-offerings-services'] })
      toast.success('Service deleted')
      setDeleteConfirm(null)
    },
    onError: () => toast.error('Failed to delete service'),
  })

  const squareImportMutation = useMutation({
    mutationFn: () => offeringsApi.importSquareServices(brandFilter),
    onMutate: () => setSquareAction('import'),
    onSuccess: (res) => {
      showSquareResultToast('Square import complete', res.data.data)
      qc.invalidateQueries({ queryKey: ['admin-offerings-services'] })
    },
    onError: () => toast.error('Square import failed'),
    onSettled: () => setSquareAction(null),
  })

  const squarePushAllMutation = useMutation({
    mutationFn: () => offeringsApi.pushSquareServices(brandFilter || undefined),
    onMutate: () => setSquareAction('push-all'),
    onSuccess: (res) => {
      showSquareResultToast('Square push complete', res.data.data)
      qc.invalidateQueries({ queryKey: ['admin-offerings-services'] })
    },
    onError: () => toast.error('Square push failed'),
    onSettled: () => setSquareAction(null),
  })

  const squareSyncMutation = useMutation({
    mutationFn: () => offeringsApi.syncSquareServices(brandFilter),
    onMutate: () => setSquareAction('sync'),
    onSuccess: (res) => {
      showSquareResultToast('Square sync complete', res.data.data)
      qc.invalidateQueries({ queryKey: ['admin-offerings-services'] })
    },
    onError: () => toast.error('Square sync failed'),
    onSettled: () => setSquareAction(null),
  })

  const squarePushOneMutation = useMutation({
    mutationFn: (id: string) => offeringsApi.pushSquareService(id),
    onMutate: (id) => setSquareAction(id),
    onSuccess: () => {
      toast.success('Service pushed to Square')
      qc.invalidateQueries({ queryKey: ['admin-offerings-services'] })
    },
    onError: () => toast.error('Square push failed'),
    onSettled: () => setSquareAction(null),
  })

  function openCreate() {
    setEditing(null)
    setForm({ ...emptyForm, brandId: brandFilter || brands[0]?.id || '' })
    setShowModal(true)
  }

  function openEdit(s: ServiceOffering) {
    setEditing(s)
    setForm({
      brandId: s.brandId,
      name: s.name,
      slug: s.slug,
      shortDescription: s.shortDescription ?? '',
      description: s.description ?? '',
      category: s.category ?? '',
      priceType: s.priceType as PriceType,
      price: s.price?.toString() ?? '',
      priceMin: s.priceMin?.toString() ?? '',
      priceMax: s.priceMax?.toString() ?? '',
      currency: s.currency,
      durationMinutes: s.durationMinutes?.toString() ?? '',
      location: s.location ?? '',
      isVirtual: s.isVirtual,
      isBookable: s.isBookable,
      isActive: s.isActive,
      isAutoBook: s.isAutoBook,
      experienceType: s.experienceType,
      featuredImageAssetId: s.featuredImageAssetId ?? '',
      sortOrder: s.sortOrder.toString(),
      seoTitle: '',
      seoDescription: '',
    })
    setShowModal(true)
  }

  function closeModal() {
    setShowModal(false)
    setEditing(null)
    setForm(emptyForm)
  }

  function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (!form.brandId) {
      toast.error('Choose a brand before saving this service')
      return
    }

    saveMutation.mutate({
      brandId: form.brandId,
      name: form.name,
      slug: form.slug || undefined,
      shortDescription: form.shortDescription || undefined,
      description: form.description || undefined,
      category: form.category || undefined,
      priceType: form.priceType,
      price: form.price ? parseFloat(form.price) : undefined,
      priceMin: form.priceMin ? parseFloat(form.priceMin) : undefined,
      priceMax: form.priceMax ? parseFloat(form.priceMax) : undefined,
      currency: form.currency,
      durationMinutes: form.durationMinutes ? parseInt(form.durationMinutes) : undefined,
      location: form.location || undefined,
      isVirtual: form.isVirtual,
      isBookable: form.isBookable,
      isActive: form.isActive,
      isAutoBook: form.isAutoBook,
      experienceType: form.experienceType,
      featuredImageAssetId: form.featuredImageAssetId || undefined,
      sortOrder: parseInt(form.sortOrder) || 0,
      seoTitle: form.seoTitle || undefined,
      seoDescription: form.seoDescription || undefined,
    })
  }

  function set(key: keyof FormState, value: unknown) {
    setForm(f => ({ ...f, [key]: value }))
  }

  function showSquareResultToast(title: string, result?: SquareServiceCatalogSyncResult) {
    if (!result) {
      toast.success(title)
      return
    }

    const pieces = [
      result.inserted ? `${result.inserted} added` : '',
      result.updated ? `${result.updated} updated` : '',
      result.pushed ? `${result.pushed} pushed` : '',
      result.errors ? `${result.errors} errors` : '',
    ].filter(Boolean)

    toast.success(`${title}${pieces.length ? `: ${pieces.join(', ')}` : ''}`)
  }

  return (
    <div className="p-6">
      <div className="flex items-center justify-between mb-6">
        <div>
          <h1 className="text-2xl font-semibold text-gray-900">Services</h1>
          <p className="text-sm text-gray-500 mt-1">{services.length} services</p>
        </div>
        <div className="flex items-center gap-2">
          <button
            onClick={() => squareImportMutation.mutate()}
            disabled={!brandFilter || squareAction !== null}
            className="flex items-center gap-2 px-3 py-2 border border-gray-200 text-gray-700 rounded-xl text-sm font-medium hover:bg-gray-50 disabled:opacity-50 transition-colors"
            title={brandFilter ? 'Import services from Square into the selected brand' : 'Select a brand before importing'}
          >
            <RefreshCw size={16} />
            Import Square
          </button>
          <button
            onClick={() => squarePushAllMutation.mutate()}
            disabled={squareAction !== null}
            className="flex items-center gap-2 px-3 py-2 border border-gray-200 text-gray-700 rounded-xl text-sm font-medium hover:bg-gray-50 disabled:opacity-50 transition-colors"
            title="Push local active services to Square"
          >
            <UploadCloud size={16} />
            Push All
          </button>
          <button
            onClick={() => squareSyncMutation.mutate()}
            disabled={!brandFilter || squareAction !== null}
            className="flex items-center gap-2 px-3 py-2 border border-sacred-200 text-sacred-800 rounded-xl text-sm font-medium hover:bg-sacred-50 disabled:opacity-50 transition-colors"
            title={brandFilter ? 'Import from Square, then push local services back to Square' : 'Select a brand before syncing'}
          >
            <Link2 size={16} />
            Sync
          </button>
          <button
            onClick={openCreate}
            className="flex items-center gap-2 px-4 py-2 bg-yoga-700 text-white rounded-xl text-sm font-medium hover:bg-yoga-800 transition-colors"
          >
            <Plus size={16} />
            New Service
          </button>
        </div>
      </div>

      {/* Filters */}
      <div className="flex flex-wrap items-center gap-3 mb-6">
        <select
          value={brandFilter}
          onChange={e => setBrandFilter(e.target.value)}
          className="text-sm border border-gray-200 rounded-lg px-3 py-1.5 text-gray-700 focus:outline-none focus:ring-2 focus:ring-yoga-500"
        >
          <option value="">All brands</option>
          {brands.map((b: Brand) => (
            <option key={b.id} value={b.id}>{b.name}</option>
          ))}
        </select>
        {!brandFilter && (
          <p className="text-xs text-gray-500">
            Select a brand to import or sync Square services.
          </p>
        )}
      </div>

      {isLoading ? (
        <div className="p-12 text-center text-gray-400 text-sm">Loading...</div>
      ) : services.length === 0 ? (
        <div className="p-12 text-center text-gray-400 text-sm">No services found.</div>
      ) : (
        <div className="bg-white border border-gray-200 rounded-xl overflow-hidden">
          <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="bg-gray-50 border-b border-gray-200">
              <tr>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Service</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Brand</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Category</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Price</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Duration</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Status</th>
                <th className="px-4 py-3 text-right font-medium text-gray-600">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-100">
              {services.map(s => (
                <tr key={s.id} className="hover:bg-gray-50 transition-colors">
                  <td className="px-4 py-3">
                    <div className="font-medium text-gray-900">{s.name}</div>
                    {s.shortDescription && (
                      <div className="text-xs text-gray-400 mt-0.5 max-w-xs truncate">{s.shortDescription}</div>
                    )}
                  </td>
                  <td className="px-4 py-3 text-gray-600 text-xs">{brandName(s.brandId)}</td>
                  <td className="px-4 py-3 text-gray-600">{s.category ?? '—'}</td>
                  <td className="px-4 py-3 text-gray-700 font-medium">{formatPrice(s)}</td>
                  <td className="px-4 py-3 text-gray-600">
                    {s.durationMinutes ? `${s.durationMinutes}m` : '—'}
                  </td>
                  <td className="px-4 py-3">
                    <div className="flex flex-col gap-1">
                      <span className={`inline-flex items-center px-2 py-0.5 rounded-full text-xs font-medium w-fit ${s.isActive ? 'bg-green-100 text-green-700' : 'bg-gray-100 text-gray-500'}`}>
                        {s.isActive ? 'Active' : 'Inactive'}
                      </span>
                      <span className={`inline-flex items-center px-2 py-0.5 rounded-full text-xs font-medium w-fit ${s.experienceType === 'Private' ? 'bg-purple-50 text-purple-700' : 'bg-indigo-50 text-indigo-600'}`}>
                        {s.experienceType === 'Private' ? 'Private' : 'Group'}
                      </span>
                      {s.externalSquareItemId && (
                        <span className="inline-flex items-center px-2 py-0.5 rounded-full text-xs bg-amber-50 text-amber-700 w-fit">Square synced</span>
                      )}
                      {s.isBookable && (
                        <span className="inline-flex items-center px-2 py-0.5 rounded-full text-xs bg-blue-50 text-blue-600 w-fit">Bookable</span>
                      )}
                    </div>
                  </td>
                  <td className="px-4 py-3 text-right">
                    <div className="flex items-center justify-end gap-2">
                      <button
                        onClick={() => squarePushOneMutation.mutate(s.id)}
                        disabled={squareAction !== null}
                        className="p-1.5 text-gray-400 hover:text-amber-700 transition-colors rounded disabled:opacity-50"
                        title="Push to Square"
                      >
                        <UploadCloud size={14} />
                      </button>
                      <button
                        onClick={() => openEdit(s)}
                        className="p-1.5 text-gray-400 hover:text-yoga-700 transition-colors rounded"
                        title="Edit"
                      >
                        <Pencil size={14} />
                      </button>
                      <button
                        onClick={() => setDeleteConfirm({ id: s.id, name: s.name, isSynced: !!s.externalSquareItemId, deleteFromSquare: false })}
                        className="p-1.5 text-gray-400 hover:text-red-600 transition-colors rounded"
                        title="Delete"
                      >
                        <Trash2 size={14} />
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          </div>
        </div>
      )}

      {/* Create / Edit Modal */}
      {showModal && (
        <div className="fixed inset-0 z-50 flex items-start justify-end">
          <div className="absolute inset-0 bg-black/40" onClick={closeModal} />
          <div className="relative bg-white h-full w-full max-w-lg overflow-y-auto shadow-2xl flex flex-col">
            <div className="flex items-center justify-between p-5 border-b border-gray-200 shrink-0">
              <h2 className="font-semibold text-gray-900">{editing ? 'Edit Service' : 'New Service'}</h2>
              <button onClick={closeModal} className="text-gray-400 hover:text-gray-600">
                <X size={20} />
              </button>
            </div>

            <form onSubmit={handleSubmit} className="flex-1 p-5 space-y-4 overflow-y-auto">
              <div>
                <label className="block text-xs font-medium text-gray-700 mb-1">Brand *</label>
                <select value={form.brandId} onChange={e => set('brandId', e.target.value)} required
                  className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500">
                  <option value="">Select brand</option>
                  {brands.map((b: Brand) => <option key={b.id} value={b.id}>{b.name}</option>)}
                </select>
              </div>

              <div>
                <label className="block text-xs font-medium text-gray-700 mb-1">Name *</label>
                <input value={form.name} onChange={e => set('name', e.target.value)} required
                  className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                  placeholder="60-Minute Swedish Massage" />
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-medium text-gray-700 mb-1">Slug</label>
                  <input value={form.slug} onChange={e => set('slug', e.target.value)}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                    placeholder="auto-generated" />
                </div>
                <div>
                  <label className="block text-xs font-medium text-gray-700 mb-1">Category</label>
                  <select value={form.category} onChange={e => set('category', e.target.value)}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                  >
                    <option value="">No category</option>
                    {categoryOptions.map(category => (
                      <option key={category} value={category}>{category}</option>
                    ))}
                  </select>
                </div>
              </div>

              <div>
                <label className="block text-xs font-medium text-gray-700 mb-1">Short Description</label>
                <input value={form.shortDescription} onChange={e => set('shortDescription', e.target.value)}
                  className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                  placeholder="Brief tagline shown in listings" />
              </div>

              <div>
                <label className="block text-xs font-medium text-gray-700 mb-1">Description</label>
                <textarea value={form.description} onChange={e => set('description', e.target.value)} rows={3}
                  className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500 resize-none"
                  placeholder="Full description..." />
              </div>

              <div>
                <label className="block text-xs font-medium text-gray-700 mb-1">Service Image</label>
                <div className="grid grid-cols-[96px_1fr] gap-3">
                  <div className="w-24 h-24 rounded-xl overflow-hidden bg-gray-100 border border-gray-200 flex items-center justify-center">
                    {selectedImage?.publicUrl ? (
                      <div
                        className="w-full h-full bg-cover bg-center"
                        style={{ backgroundImage: `url(${selectedImage.publicUrl})` }}
                        aria-label={selectedImage.altText ?? selectedImage.fileName}
                      />
                    ) : (
                      <ImageIcon size={24} className="text-gray-400" />
                    )}
                  </div>
                  <div className="space-y-2 min-w-0">
                    <select
                      value={form.featuredImageAssetId}
                      onChange={e => set('featuredImageAssetId', e.target.value)}
                      className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                    >
                      <option value="">No image</option>
                      {mediaAssets.map((asset: Asset) => (
                        <option key={asset.id} value={asset.id}>
                          {asset.altText || asset.originalFileName || asset.fileName}
                        </option>
                      ))}
                    </select>
                    {form.featuredImageAssetId && (
                      <button
                        type="button"
                        onClick={() => set('featuredImageAssetId', '')}
                        className="text-xs font-medium text-gray-500 hover:text-red-600"
                      >
                        Remove image
                      </button>
                    )}
                    <p className="text-xs text-gray-400">Images come from the Media Library.</p>
                  </div>
                </div>
              </div>

              {/* Pricing */}
              <div>
                <label className="block text-xs font-medium text-gray-700 mb-1">Price Type *</label>
                <select
                  value={form.priceType}
                  onChange={e => {
                    const nextType = e.target.value as PriceType
                    set('priceType', nextType)
                    if (nextType === 'Free' || nextType === 'Donation') set('isAutoBook', true)
                  }}
                  className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500">
                  {PRICE_TYPES.map(t => <option key={t} value={t}>{t}</option>)}
                </select>
              </div>

              {form.priceType === 'Fixed' || form.priceType === 'Variable' ? (
                <div>
                  <label className="block text-xs font-medium text-gray-700 mb-1">Price ($)</label>
                  <input type="number" step="0.01" min="0" value={form.price} onChange={e => set('price', e.target.value)}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                    placeholder="90.00" />
                </div>
              ) : form.priceType === 'SlidingScale' ? (
                <div className="grid grid-cols-2 gap-3">
                  <div>
                    <label className="block text-xs font-medium text-gray-700 mb-1">Min Price ($)</label>
                    <input type="number" step="0.01" min="0" value={form.priceMin} onChange={e => set('priceMin', e.target.value)}
                      className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500" />
                  </div>
                  <div>
                    <label className="block text-xs font-medium text-gray-700 mb-1">Max Price ($)</label>
                    <input type="number" step="0.01" min="0" value={form.priceMax} onChange={e => set('priceMax', e.target.value)}
                      className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500" />
                  </div>
                </div>
              ) : null}

              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="block text-xs font-medium text-gray-700 mb-1">Duration (minutes)</label>
                  <input type="number" min="0" value={form.durationMinutes} onChange={e => set('durationMinutes', e.target.value)}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                    placeholder="60" />
                </div>
                <div>
                  <label className="block text-xs font-medium text-gray-700 mb-1">Sort Order</label>
                  <input type="number" value={form.sortOrder} onChange={e => set('sortOrder', e.target.value)}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500" />
                </div>
              </div>

              <div>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input type="checkbox" checked={form.isVirtual} onChange={e => set('isVirtual', e.target.checked)}
                    className="rounded border-gray-300 text-yoga-600 focus:ring-yoga-500" />
                  <span className="text-sm text-gray-700">Virtual / Online service</span>
                </label>
              </div>

              {!form.isVirtual && (
                <div>
                  <label className="block text-xs font-medium text-gray-700 mb-1">Location</label>
                  <input value={form.location} onChange={e => set('location', e.target.value)}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                    placeholder="Studio" />
                </div>
              )}

              <div className="flex items-center gap-6">
                <label className="flex items-center gap-2 cursor-pointer">
                  <input type="checkbox" checked={form.isBookable} onChange={e => set('isBookable', e.target.checked)}
                    className="rounded border-gray-300 text-yoga-600 focus:ring-yoga-500" />
                  <span className="text-sm text-gray-700">Bookable</span>
                </label>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input type="checkbox" checked={form.isActive} onChange={e => set('isActive', e.target.checked)}
                    className="rounded border-gray-300 text-yoga-600 focus:ring-yoga-500" />
                  <span className="text-sm text-gray-700">Active</span>
                </label>
              </div>

              <div>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input type="checkbox" checked={form.isAutoBook} onChange={e => set('isAutoBook', e.target.checked)}
                    className="rounded border-gray-300 text-yoga-600 focus:ring-yoga-500" />
                  <span className="text-sm text-gray-700">Auto-book (confirm instantly, no approval needed)</span>
                </label>
                <p className="text-xs text-gray-400 mt-1 ml-6">
                  Defaults on for Free/Donation pricing. When enabled, requests skip the approve/deny step and go straight onto the calendar — good for free or donation-based signups where you just want the list of who&apos;s coming.
                </p>
              </div>

              <div>
                <label className="block text-xs font-medium text-gray-700 mb-1">Experience Type *</label>
                <select value={form.experienceType} onChange={e => set('experienceType', e.target.value as 'Group' | 'Private')}
                  className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500">
                  <option value="Group">Group — recurring class, requires approval</option>
                  <option value="Private">Private — one-on-one, books instantly from Square</option>
                </select>
                <p className="text-xs text-gray-400 mt-1">
                  Private only works correctly when this service is linked to a Square catalog item (via Import/Sync from Square) with real availability set up there.
                </p>
              </div>

              {/* SEO */}
              <div className="pt-2 border-t border-gray-100">
                <p className="text-xs font-medium text-gray-500 mb-3">SEO (optional)</p>
                <div className="space-y-3">
                  <input value={form.seoTitle} onChange={e => set('seoTitle', e.target.value)}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500"
                    placeholder="SEO Title" />
                  <textarea value={form.seoDescription} onChange={e => set('seoDescription', e.target.value)} rows={2}
                    className="w-full border border-gray-200 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-yoga-500 resize-none"
                    placeholder="Meta description" />
                </div>
              </div>
            </form>

            <div className="p-5 border-t border-gray-200 flex justify-end gap-3 shrink-0">
              <button onClick={closeModal} type="button"
                className="px-4 py-2 text-sm text-gray-600 hover:text-gray-900 transition-colors">
                Cancel
              </button>
              <button
                onClick={handleSubmit}
                disabled={saveMutation.isPending}
                className="px-5 py-2 bg-yoga-700 text-white rounded-xl text-sm font-medium hover:bg-yoga-800 transition-colors disabled:opacity-50"
              >
                {saveMutation.isPending ? 'Saving…' : editing ? 'Save Changes' : 'Create Service'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Delete Confirm */}
      {deleteConfirm && (
        <div className="fixed inset-0 z-50 flex items-center justify-center">
          <div className="absolute inset-0 bg-black/40" onClick={() => setDeleteConfirm(null)} />
          <div className="relative bg-white rounded-2xl shadow-xl p-6 max-w-sm mx-4 w-full">
            <h3 className="font-semibold text-gray-900 mb-2">Delete service?</h3>
            <p className="text-sm text-gray-500 mb-4">This will remove {deleteConfirm.name} from the website admin.</p>
            {deleteConfirm.isSynced && (
              <label className="mb-5 flex items-center gap-2 text-sm text-gray-700">
                <input
                  type="checkbox"
                  checked={deleteConfirm.deleteFromSquare}
                  onChange={e => setDeleteConfirm(d => d ? { ...d, deleteFromSquare: e.target.checked } : d)}
                  className="rounded border-gray-300 text-yoga-600 focus:ring-yoga-500"
                />
                Also delete it from Square
              </label>
            )}
            <div className="flex gap-3 justify-end">
              <button onClick={() => setDeleteConfirm(null)}
                className="px-4 py-2 text-sm text-gray-600 hover:text-gray-900">Cancel</button>
              <button
                onClick={() => deleteMutation.mutate({ id: deleteConfirm.id, deleteFromSquare: deleteConfirm.deleteFromSquare })}
                disabled={deleteMutation.isPending}
                className="px-4 py-2 bg-red-600 text-white rounded-xl text-sm font-medium hover:bg-red-700 disabled:opacity-50">
                {deleteMutation.isPending ? 'Deleting…' : 'Delete'}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
