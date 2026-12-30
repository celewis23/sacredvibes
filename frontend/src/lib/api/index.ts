import { apiClient } from './client'
import type {
  ApiResponse, PagedResult, BlogPostSummary, BlogPost, BlogCategory, BlogTag,
  Asset, ServiceOffering, EventOffering, Booking, BookingRequest, AvailabilitySlot,
  Subscriber, SubscriberTag, ConsentStatus, AuthResponse, Brand, Lead, DashboardStats,
  SitePage, AdminUser, ImportJob, SquareServiceCatalogSyncResult, SquareServicePushResult,
  EventbriteEventSyncResult, EventbriteEventPushResult, EventbriteDiagnosticsResult,
  EmailMailboxSettings, EmailFolder, EmailMessageList, EmailMessage, EmailContact, EmailRecipientGroup,
  EmailMessageRef, EmailBulkActionResult,
  EmailSendAttachment, EmailSignature, EmailLayout, EmailTemplate,
  StudioLibrary, StudioContentItem, MemberSubscription,
  ProjectSummary, Project, ProjectImage, ProjectTrack,
  AdminAssistantSettings,
  SocialLinks,
  NewsletterTemplate, NewsletterBannerFields, Newsletter, NewsletterListItem,
  NewsletterStatus, NewsletterRecipientLog,
  Proposal, ProposalListItem, ProposalStatus, ProposalBannerFields, PublicProposal,
  VisitListItem, VisitDetail, PaymentMethod, OtherPaymentType, PaymentAttempt,
  PaymentsRow, SquareCheckInSettings,
} from '@/types'

// ── Auth ──────────────────────────────────────────────────────────────────────

export const authApi = {
  login: (email: string, password: string) =>
    apiClient.post<ApiResponse<AuthResponse>>('/auth/login', { email, password }),
  register: (data: { email: string; firstName: string; lastName: string; password: string }) =>
    apiClient.post<ApiResponse<AuthResponse>>('/auth/register', data),
  refresh: (refreshToken: string) =>
    apiClient.post<ApiResponse<AuthResponse>>('/auth/refresh', { refreshToken }),
  logout: (refreshToken: string) =>
    apiClient.post('/auth/logout', { refreshToken }),
  forgotPassword: (email: string) =>
    apiClient.post('/auth/forgot-password', { email }),
  resetPassword: (data: { email: string; token: string; newPassword: string }) =>
    apiClient.post('/auth/reset-password', data),
  me: () =>
    apiClient.get<ApiResponse<AuthResponse['user']>>('/auth/me'),
  updateProfile: (data: { firstName: string; lastName: string; bio?: string }) =>
    apiClient.put('/auth/me', data),
  changePassword: (data: { currentPassword: string; newPassword: string }) =>
    apiClient.post('/auth/change-password', data),
}

// ── Blog ──────────────────────────────────────────────────────────────────────

export const blogApi = {
  getPosts: (params: {
    brandSlug?: string; category?: string; tag?: string; page?: number; pageSize?: number
  }) => apiClient.get<ApiResponse<PagedResult<BlogPostSummary>>>('/blog/posts', { params }),

  getPost: (slug: string, brandSlug?: string) =>
    apiClient.get<ApiResponse<BlogPost>>(`/blog/posts/${slug}`, { params: { brandSlug } }),

  getCategories: (brandSlug?: string) =>
    apiClient.get<ApiResponse<BlogCategory[]>>('/blog/categories', { params: { brandSlug } }),

  getTags: (brandSlug?: string) =>
    apiClient.get<ApiResponse<BlogTag[]>>('/blog/tags', { params: { brandSlug } }),

  // Admin
  adminGetPosts: (params: Record<string, unknown>) =>
    apiClient.get<ApiResponse<PagedResult<BlogPostSummary>>>('/blog/admin/posts', { params }),

  adminGetPost: (id: string) =>
    apiClient.get<ApiResponse<BlogPost>>(`/blog/admin/posts/${id}`),

  adminCreatePost: (data: unknown) =>
    apiClient.post<ApiResponse<BlogPost>>('/blog/admin/posts', data),

  adminUpdatePost: (id: string, data: unknown) =>
    apiClient.put<ApiResponse<BlogPost>>(`/blog/admin/posts/${id}`, data),

  adminDeletePost: (id: string) =>
    apiClient.delete(`/blog/admin/posts/${id}`),
}

// ── Assets ────────────────────────────────────────────────────────────────────

export const assetsApi = {
  getAssets: (params: Record<string, unknown>) =>
    apiClient.get<ApiResponse<PagedResult<Asset>>>('/assets', { params }),

  getAsset: (id: string) =>
    apiClient.get<ApiResponse<Asset>>(`/assets/${id}`),

  upload: (formData: FormData) =>
    apiClient.post<ApiResponse<Asset[]>>('/assets/upload', formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    }),

  update: (id: string, data: unknown) =>
    apiClient.put<ApiResponse<Asset>>(`/assets/${id}`, data),

  delete: (id: string) =>
    apiClient.delete(`/assets/${id}`),
}

// ── Services & Events ─────────────────────────────────────────────────────────

export const servicesApi = {
  getServices: (params?: { brandId?: string; category?: string }) =>
    apiClient.get<ApiResponse<ServiceOffering[]>>('/bookings/services', { params }),

  getEvents: (params?: { brandId?: string; soundOnTheRiver?: boolean; upcomingOnly?: boolean }) =>
    apiClient.get<ApiResponse<EventOffering[]>>('/bookings/events', { params }),
}

// ── Bookings ──────────────────────────────────────────────────────────────────

export const bookingsApi = {
  createBooking: (data: BookingRequest) =>
    apiClient.post<ApiResponse<Booking>>('/bookings', data),

  createCheckout: (bookingId: string, returnUrl: string, cancelUrl: string) =>
    apiClient.post<ApiResponse<{ checkoutUrl: string }>>(`/bookings/${bookingId}/checkout`, {
      bookingId, returnUrl, cancelUrl,
    }),

  getBooking: (id: string) =>
    apiClient.get<ApiResponse<Booking>>(`/bookings/${id}`),

  getAvailability: (serviceId: string, days = 14) =>
    apiClient.get<ApiResponse<AvailabilitySlot[]>>(`/bookings/services/${serviceId}/availability`, { params: { days } }),

  getServices: (brandId?: string) =>
    apiClient.get<ApiResponse<ServiceOffering[]>>('/bookings/services', { params: brandId ? { brandId } : {} }),

  getEvents: (brandId?: string) =>
    apiClient.get<ApiResponse<EventOffering[]>>('/bookings/events', { params: brandId ? { brandId } : {} }),

  // Admin
  adminGetBookings: (params: Record<string, unknown>) =>
    apiClient.get<ApiResponse<PagedResult<Booking>>>('/bookings', { params }),

  adminUpdateStatus: (id: string, status: string, adminNotes?: string) =>
    apiClient.patch(`/bookings/${id}/status`, { status, adminNotes }),

  adminUpdateBooking: (id: string, data: {
    serviceOfferingId?: string | null
    eventOfferingId?: string | null
    bookingType?: string
    amount?: number
    notes?: string
  }) => apiClient.patch(`/bookings/${id}`, data),

  adminDeleteBooking: (id: string) =>
    apiClient.delete<ApiResponse<boolean>>(`/bookings/${id}`),

  adminApprove: (id: string, confirmRequestedStartAt?: string) =>
    apiClient.post<ApiResponse<Booking>>(`/bookings/${id}/approve`, { confirmRequestedStartAt }),

  adminDeny: (id: string, reason?: string) =>
    apiClient.post<ApiResponse<Booking>>(`/bookings/${id}/deny`, { reason }),

  adminReschedule: (id: string, newStartAt: string, newEndAt?: string, timeZone?: string) =>
    apiClient.post<ApiResponse<Booking>>(`/bookings/${id}/reschedule`, { newStartAt, newEndAt, timeZone }),

  getCalendarBookings: (start: string, end: string) =>
    apiClient.get<ApiResponse<Booking[]>>('/bookings/calendar', { params: { start, end } }),
}

// ── Email Templates ────────────────────────────────────────────────────────────

export const emailTemplatesApi = {
  getAll: () =>
    apiClient.get<ApiResponse<EmailTemplate[]>>('/email-templates'),

  save: (key: string, data: { subject: string; htmlBody: string }) =>
    apiClient.put<ApiResponse<EmailTemplate>>(`/email-templates/${key}`, data),

  reset: (key: string) =>
    apiClient.post<ApiResponse<EmailTemplate>>(`/email-templates/${key}/reset`),

  sendPreview: (key: string, toEmail: string) =>
    apiClient.post<ApiResponse<string>>(`/email-templates/${key}/preview`, { toEmail }),

  getAutomation: (key: string) =>
    apiClient.get<ApiResponse<{ enabled: boolean }>>(`/email-templates/${key}/automation`),

  setAutomation: (key: string, enabled: boolean) =>
    apiClient.put<ApiResponse<{ enabled: boolean }>>(`/email-templates/${key}/automation`, { enabled }),
}

// ── Newsletter Templates ──────────────────────────────────────────────────────

export interface SaveNewsletterTemplateData {
  name: string
  description?: string
  header: NewsletterBannerFields
  bodyContentHtml: string
  footer: NewsletterBannerFields
}

export const newsletterTemplatesApi = {
  getAll: () =>
    apiClient.get<ApiResponse<NewsletterTemplate[]>>('/newsletter-templates'),

  get: (id: string) =>
    apiClient.get<ApiResponse<NewsletterTemplate>>(`/newsletter-templates/${id}`),

  create: (data: SaveNewsletterTemplateData) =>
    apiClient.post<ApiResponse<NewsletterTemplate>>('/newsletter-templates', data),

  update: (id: string, data: SaveNewsletterTemplateData) =>
    apiClient.put<ApiResponse<NewsletterTemplate>>(`/newsletter-templates/${id}`, data),

  delete: (id: string) =>
    apiClient.delete<ApiResponse<object>>(`/newsletter-templates/${id}`),
}

// ── Newsletters ───────────────────────────────────────────────────────────────

export interface UpdateNewsletterData {
  name: string
  subject: string
  header: NewsletterBannerFields
  bodyContentHtml: string
  footer: NewsletterBannerFields
}

export const newslettersApi = {
  getAll: (params: { page?: number; pageSize?: number; status?: NewsletterStatus }) =>
    apiClient.get<ApiResponse<PagedResult<NewsletterListItem>>>('/newsletters', { params }),

  get: (id: string) =>
    apiClient.get<ApiResponse<Newsletter>>(`/newsletters/${id}`),

  create: (data: { name: string; subject: string; templateId?: string }) =>
    apiClient.post<ApiResponse<Newsletter>>('/newsletters', data),

  update: (id: string, data: UpdateNewsletterData) =>
    apiClient.put<ApiResponse<Newsletter>>(`/newsletters/${id}`, data),

  delete: (id: string) =>
    apiClient.delete<ApiResponse<object>>(`/newsletters/${id}`),

  schedule: (id: string, data: { recipientGroupId: string; scheduledAtUtc: string }) =>
    apiClient.post<ApiResponse<Newsletter>>(`/newsletters/${id}/schedule`, data),

  cancel: (id: string) =>
    apiClient.post<ApiResponse<Newsletter>>(`/newsletters/${id}/cancel`),

  sendNow: (id: string, data: { recipientGroupId: string }) =>
    apiClient.post<ApiResponse<Newsletter>>(`/newsletters/${id}/send-now`, data),

  sendTest: (id: string, testEmail: string) =>
    apiClient.post<ApiResponse<object>>(`/newsletters/${id}/send-test`, { testEmail }),

  preview: (id: string) =>
    apiClient.get<ApiResponse<{ html: string }>>(`/newsletters/${id}/preview`),

  getRecipientLogs: (id: string, params?: { page?: number; pageSize?: number }) =>
    apiClient.get<ApiResponse<PagedResult<NewsletterRecipientLog>>>(`/newsletters/${id}/recipient-logs`, { params }),
}

// ── Proposals ─────────────────────────────────────────────────────────────────

export interface SaveProposalLineItemData {
  description: string
  price: number
  sortOrder: number
  serviceOfferingId?: string
}

export interface UpdateProposalData {
  title: string
  subject: string
  recipientName: string
  recipientEmail: string
  header: ProposalBannerFields
  bodyContentHtml: string
  footer: ProposalBannerFields
  lineItems: SaveProposalLineItemData[]
}

export const proposalsApi = {
  getAll: (params: { page?: number; pageSize?: number; status?: ProposalStatus }) =>
    apiClient.get<ApiResponse<PagedResult<ProposalListItem>>>('/proposals', { params }),

  get: (id: string) =>
    apiClient.get<ApiResponse<Proposal>>(`/proposals/${id}`),

  create: (data: { title: string }) =>
    apiClient.post<ApiResponse<Proposal>>('/proposals', data),

  update: (id: string, data: UpdateProposalData) =>
    apiClient.put<ApiResponse<Proposal>>(`/proposals/${id}`, data),

  delete: (id: string) =>
    apiClient.delete<ApiResponse<object>>(`/proposals/${id}`),

  send: (id: string, data: { coverNote?: string }) =>
    apiClient.post<ApiResponse<Proposal>>(`/proposals/${id}/send`, data, { timeout: 60000 }),

  sendTest: (id: string, testEmail: string) =>
    apiClient.post<ApiResponse<object>>(`/proposals/${id}/test-send`, { testEmail }, { timeout: 60000 }),

  preview: (id: string) =>
    apiClient.get<ApiResponse<{ html: string }>>(`/proposals/${id}/preview`),

  pdfUrl: (id: string) => `${apiClient.defaults.baseURL}/proposals/${id}/pdf`,

  // Public — no auth needed, hit directly by the "View Proposal Online" page.
  getPublic: (id: string) =>
    apiClient.get<ApiResponse<PublicProposal>>(`/proposals/${id}/public`),

  publicPdfUrl: (id: string) => `${apiClient.defaults.baseURL}/proposals/${id}/public/pdf`,
}

// ── Leads ─────────────────────────────────────────────────────────────────────

export const leadsApi = {
  submitLead: (data: Record<string, unknown>) =>
    apiClient.post<ApiResponse<{ id: string; message: string }>>('/leads', data),

  // Admin
  adminGetLeads: (params: Record<string, unknown>) =>
    apiClient.get<ApiResponse<PagedResult<Lead>>>('/leads', { params }),

  adminUpdateLead: (id: string, data: { status?: string; adminNotes?: string }) =>
    apiClient.patch(`/leads/${id}`, data),
}

// ── Subscribers ───────────────────────────────────────────────────────────────

export const subscribersApi = {
  getSubscribers: (params: Record<string, unknown>) =>
    apiClient.get<ApiResponse<PagedResult<Subscriber>>>('/subscribers', { params }),

  getSubscriber: (id: string) =>
    apiClient.get<ApiResponse<Subscriber>>(`/subscribers/${id}`),

  createSubscriber: (data: {
    email: string
    firstName?: string
    lastName?: string
    phone?: string
    isSubscribed?: boolean
    consentStatus?: ConsentStatus
    notes?: string
    tagIds?: string[]
  }) => apiClient.post<ApiResponse<Subscriber>>('/subscribers', data),

  updateSubscriber: (id: string, data: {
    firstName?: string
    lastName?: string
    phone?: string
    isSubscribed: boolean
    consentStatus: ConsentStatus
    notes?: string
    tagIds?: string[]
  }) => apiClient.put<ApiResponse<Subscriber>>(`/subscribers/${id}`, data),

  deleteSubscriber: (id: string) =>
    apiClient.delete(`/subscribers/${id}`),

  unsubscribe: (id: string) =>
    apiClient.post<ApiResponse<{ message: string }>>('/subscribers/unsubscribe', { id }),

  getTags: () =>
    apiClient.get<ApiResponse<SubscriberTag[]>>('/subscribers/tags'),

  importFromSquare: () =>
    apiClient.post('/subscribers/import/square'),

  importFromStripe: () =>
    apiClient.post('/subscribers/import/stripe'),

  previewCsv: (formData: FormData) =>
    apiClient.post('/subscribers/import/csv/preview', formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    }),

  importCsv: (formData: FormData) =>
    apiClient.post('/subscribers/import/csv', formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    }),

  exportCsv: (params?: Record<string, unknown>) =>
    apiClient.get('/subscribers/export/csv', { params, responseType: 'blob' }),
}

// ── Dashboard ─────────────────────────────────────────────────────────────────

export const dashboardApi = {
  getStats: () =>
    apiClient.get<ApiResponse<DashboardStats>>('/dashboard/stats'),

  getBrands: () =>
    apiClient.get<ApiResponse<Brand[]>>('/dashboard/brands'),
}

// ── Settings ─────────────────────────────────────────────────────────────────

export const settingsApi = {
  getAdminAssistant: () =>
    apiClient.get<ApiResponse<AdminAssistantSettings>>('/settings/admin-assistant'),

  saveAdminAssistant: (data: {
    isEnabled: boolean
    provider: 'OpenAI' | 'Anthropic'
    model: string
    imageModel: string
    apiKey?: string
  }) => apiClient.put<ApiResponse<AdminAssistantSettings>>('/settings/admin-assistant', data),

  getSocialLinks: () =>
    apiClient.get<ApiResponse<SocialLinks>>('/settings/social-links'),

  saveSocialLinks: (data: SocialLinks) =>
    apiClient.put<ApiResponse<SocialLinks>>('/settings/social-links', data),
}

// ── Hosting failover (Admin-only; kept off settingsApi deliberately) ────────

export type VercelHostingConfig = {
  isConfigured: boolean
  hasApiToken: boolean
  teamId: string | null
  projectId: string | null
  railwayApiUrl: string | null
  renderApiUrl: string | null
}

export type ApiHostStatus = {
  host: 'railway' | 'render' | null
  switchedAt: string | null
}

export const hostingApi = {
  getConfig: () => apiClient.get<ApiResponse<VercelHostingConfig>>('/hosting/config'),

  saveConfig: (data: {
    apiToken?: string
    teamId?: string
    projectId?: string
    railwayApiUrl?: string
    renderApiUrl?: string
  }) => apiClient.put<ApiResponse<VercelHostingConfig>>('/hosting/config', data),

  getApiHost: () => apiClient.get<ApiResponse<ApiHostStatus>>('/hosting/api-host'),

  switchApiHost: (target: 'railway' | 'render') =>
    apiClient.post<ApiResponse<ApiHostStatus>>('/hosting/api-host/switch', { target }),
}

// ── Push Notifications ───────────────────────────────────────────────────────

export const pushApi = {
  getVapidPublicKey: () =>
    apiClient.get<ApiResponse<string>>('/push/vapid-public-key'),

  subscribe: (data: { endpoint: string; p256dhKey: string; authKey: string }) =>
    apiClient.post('/push/subscribe', data),

  unsubscribe: (endpoint: string) =>
    apiClient.delete('/push/subscribe', { params: { endpoint } }),
}

// ── Offerings (Admin) ─────────────────────────────────────────────────────────

export const offeringsApi = {
  // Services
  getServices: (params?: { brandId?: string; includeInactive?: boolean }) =>
    apiClient.get<ApiResponse<ServiceOffering[]>>('/offerings/services', { params }),

  getService: (id: string) =>
    apiClient.get<ApiResponse<ServiceOffering>>(`/offerings/services/${id}`),

  createService: (data: unknown) =>
    apiClient.post<ApiResponse<ServiceOffering>>('/offerings/services', data),

  updateService: (id: string, data: unknown) =>
    apiClient.put<ApiResponse<ServiceOffering>>(`/offerings/services/${id}`, data),

  deleteService: (id: string, deleteFromSquare = false) =>
    apiClient.delete(`/offerings/services/${id}`, { params: { deleteFromSquare } }),

  importSquareServices: (brandId: string) =>
    apiClient.post<ApiResponse<SquareServiceCatalogSyncResult>>('/offerings/services/import-square', null, { params: { brandId } }),

  pushSquareServices: (brandId?: string) =>
    apiClient.post<ApiResponse<SquareServiceCatalogSyncResult>>('/offerings/services/push-square', null, { params: { brandId } }),

  syncSquareServices: (brandId: string) =>
    apiClient.post<ApiResponse<SquareServiceCatalogSyncResult>>('/offerings/services/sync-square', null, { params: { brandId } }),

  pushSquareService: (id: string) =>
    apiClient.post<ApiResponse<SquareServicePushResult>>(`/offerings/services/${id}/push-square`),

  // Events
  getEvents: (params?: { brandId?: string; includeInactive?: boolean; upcomingOnly?: boolean }) =>
    apiClient.get<ApiResponse<EventOffering[]>>('/offerings/events', { params }),

  getEvent: (id: string) =>
    apiClient.get<ApiResponse<EventOffering>>(`/offerings/events/${id}`),

  createEvent: (data: unknown) =>
    apiClient.post<ApiResponse<EventOffering>>('/offerings/events', data),

  updateEvent: (id: string, data: unknown) =>
    apiClient.put<ApiResponse<EventOffering>>(`/offerings/events/${id}`, data),

  deleteEvent: (id: string, deleteFromEventbrite = false) =>
    apiClient.delete(`/offerings/events/${id}`, { params: { deleteFromEventbrite } }),

  getEventbriteDiagnostics: () =>
    apiClient.get<ApiResponse<EventbriteDiagnosticsResult>>('/offerings/events/eventbrite-diagnostics'),

  importEventbriteEvents: (brandId: string) =>
    apiClient.post<ApiResponse<EventbriteEventSyncResult>>('/offerings/events/import-eventbrite', null, { params: { brandId } }),

  pushEventbriteEvents: (brandId?: string) =>
    apiClient.post<ApiResponse<EventbriteEventSyncResult>>('/offerings/events/push-eventbrite', null, { params: { brandId } }),

  syncEventbriteEvents: (brandId: string) =>
    apiClient.post<ApiResponse<EventbriteEventSyncResult>>('/offerings/events/sync-eventbrite', null, { params: { brandId } }),

  pushEventbriteEvent: (id: string) =>
    apiClient.post<ApiResponse<EventbriteEventPushResult>>(`/offerings/events/${id}/push-eventbrite`),
}

// ── Brands (Admin) ────────────────────────────────────────────────────────────

export const brandsApi = {
  getBrands: () =>
    apiClient.get<ApiResponse<Brand[]>>('/brands'),

  getBrand: (id: string) =>
    apiClient.get<ApiResponse<Brand>>(`/brands/${id}`),

  updateBrand: (id: string, data: unknown) =>
    apiClient.put<ApiResponse<Brand>>(`/brands/${id}`, data),
}

// ── Pages (Public) ────────────────────────────────────────────────────────────

const API_BASE = process.env.NEXT_PUBLIC_API_URL ?? 'http://localhost:5000'

export async function getPublicPageBySlug(slug: string, brandSlug?: string) {
  try {
    const url = new URL(`${API_BASE}/api/pages/public`)
    url.searchParams.set('slug', slug)
    if (brandSlug) {
      url.searchParams.set('brandSlug', brandSlug)
    }

    const res = await fetch(url.toString(), {
      next: { revalidate: 60 },
    })
    if (!res.ok) return null
    const json = await res.json()
    return json.data ?? null
  } catch {
    return null
  }
}

// ── Pages (Admin) ─────────────────────────────────────────────────────────────

export const pagesApi = {
  getPages: (params?: { brandId?: string }) =>
    apiClient.get<ApiResponse<SitePage[]>>('/pages', { params }),

  getPage: (id: string) =>
    apiClient.get<ApiResponse<SitePage>>(`/pages/${id}`),

  createPage: (data: unknown) =>
    apiClient.post<ApiResponse<SitePage>>('/pages', data),

  updatePage: (id: string, data: unknown) =>
    apiClient.put<ApiResponse<SitePage>>(`/pages/${id}`, data),

  deletePage: (id: string) =>
    apiClient.delete(`/pages/${id}`),
}

// ── Admin Users ───────────────────────────────────────────────────────────────

export const usersApi = {
  getUsers: () =>
    apiClient.get<ApiResponse<AdminUser[]>>('/auth/users'),

  createUser: (data: unknown) =>
    apiClient.post<ApiResponse<AdminUser>>('/auth/users', data),

  setActive: (userId: string, isActive: boolean) =>
    apiClient.patch(`/auth/users/${userId}/active`, { isActive }),

  updateUser: (userId: string, data: { firstName: string; lastName: string; email: string; role: string; password?: string }) =>
    apiClient.put<ApiResponse<AdminUser>>(`/auth/users/${userId}`, data),

  deleteUser: (userId: string) =>
    apiClient.delete(`/auth/users/${userId}`),
}

// ── Import Jobs ───────────────────────────────────────────────────────────────

export const importsApi = {
  getJobs: (params?: { page?: number; pageSize?: number }) =>
    apiClient.get<ApiResponse<PagedResult<ImportJob>>>('/subscribers/import/jobs', { params }),
}

// ── Email Inbox ───────────────────────────────────────────────────────────────

export const emailApi = {
  getSettings: () =>
    apiClient.get<ApiResponse<EmailMailboxSettings>>('/email/settings'),

  saveSettings: (data: Record<string, unknown>) =>
    apiClient.put<ApiResponse<EmailMailboxSettings>>('/email/settings', data),

  testConnection: () =>
    apiClient.post<ApiResponse<{ success: boolean; message: string }>>('/email/test'),

  getFolders: () =>
    apiClient.get<ApiResponse<EmailFolder[]>>('/email/folders'),

  createFolder: (data: { name: string; parentFolderId?: string }) =>
    apiClient.post<ApiResponse<EmailFolder>>('/email/folders', data),

  deleteFolder: (id: string) =>
    apiClient.delete<ApiResponse<object>>(`/email/folders/${encodeURIComponent(id)}`),

  getMessages: (params: { folderId?: string; page?: number; pageSize?: number; search?: string }) =>
    apiClient.get<ApiResponse<EmailMessageList>>('/email/messages', { params }),

  getMessage: (id: string, folderId?: string) =>
    apiClient.get<ApiResponse<EmailMessage>>(`/email/messages/${id}`, { params: { folderId } }),

  downloadAttachment: (id: string, folderId: string | undefined, index: number) =>
    apiClient.get(`/email/messages/${id}/attachments/${index}`, { params: { folderId }, responseType: 'blob' }),

  send: (data: {
    to: string[]
    cc?: string[]
    bcc?: string[]
    subject: string
    body: string
    isHtml?: boolean
    attachments?: EmailSendAttachment[]
    replyToMessageId?: string
    replyToFolderId?: string
    unsubscribeRecipients?: { email: string; subscriberId: string }[]
  }) => apiClient.post<{ message: string; newsletterId?: string; queuedCount?: number }>('/email/send', data, { timeout: 60000 }),

  markRead: (id: string, folderId: string | undefined, isRead: boolean) =>
    apiClient.patch(`/email/messages/${id}/read`, { isRead }, { params: { folderId } }),

  move: (id: string, folderId: string | undefined, destinationFolderId: string) =>
    apiClient.post(`/email/messages/${id}/move`, { destinationFolderId }, { params: { folderId } }),

  delete: (id: string, folderId?: string) =>
    apiClient.delete(`/email/messages/${id}`, { params: { folderId } }),

  bulkMarkRead: (messages: EmailMessageRef[], isRead: boolean) =>
    apiClient.post<ApiResponse<EmailBulkActionResult>>('/email/messages/bulk-read', { messages, isRead }),

  bulkMove: (messages: EmailMessageRef[], destinationFolderId: string) =>
    apiClient.post<ApiResponse<EmailBulkActionResult>>('/email/messages/bulk-move', { messages, destinationFolderId }),

  bulkDelete: (messages: EmailMessageRef[]) =>
    apiClient.post<ApiResponse<EmailBulkActionResult>>('/email/messages/bulk-delete', { messages }),

  searchContacts: (params?: { search?: string; limit?: number }) =>
    apiClient.get<ApiResponse<EmailContact[]>>('/email/contacts', { params }),

  getRecipientGroups: () =>
    apiClient.get<ApiResponse<EmailRecipientGroup[]>>('/email/recipient-groups'),

  createRecipientGroup: (data: { name: string; emails: string[] }) =>
    apiClient.post<ApiResponse<EmailRecipientGroup>>('/email/recipient-groups', data),

  getRecipientGroupContacts: (groupId: string) =>
    apiClient.get<ApiResponse<EmailContact[]>>(`/email/recipient-groups/${encodeURIComponent(groupId)}/contacts`),

  getSignatures: () =>
    apiClient.get<ApiResponse<EmailSignature[]>>('/email/signatures'),

  saveSignature: (data: { id?: string; name: string; html: string; isDefault: boolean }) =>
    apiClient.put<ApiResponse<EmailSignature>>('/email/signatures', data),

  deleteSignature: (id: string) =>
    apiClient.delete<ApiResponse<object>>(`/email/signatures/${id}`),

  getLayouts: () =>
    apiClient.get<ApiResponse<EmailLayout[]>>('/email/layouts'),

  saveLayout: (data: { id?: string; name: string; html: string; isDefault: boolean }) =>
    apiClient.put<ApiResponse<EmailLayout>>('/email/layouts', data),

  deleteLayout: (id: string) =>
    apiClient.delete<ApiResponse<object>>(`/email/layouts/${id}`),
}

// ── Digital Studio ────────────────────────────────────────────────────────────

export const studioApi = {
  // Member-facing
  getLibrary: () =>
    apiClient.get<ApiResponse<StudioLibrary>>('/studio/library'),

  getContent: (id: string) =>
    apiClient.get<ApiResponse<StudioContentItem>>(`/studio/content/${id}`),

  getSubscription: () =>
    apiClient.get<ApiResponse<MemberSubscription>>('/studio/subscription'),

  createCheckout: (tier: string) =>
    apiClient.post<ApiResponse<{ checkoutUrl: string }>>('/studio/checkout', { tier }),

  createPortal: () =>
    apiClient.post<ApiResponse<{ portalUrl: string }>>('/studio/portal'),

  // Admin
  adminListContent: () =>
    apiClient.get<ApiResponse<StudioContentItem[]>>('/studio/admin/content'),

  adminCreateContent: (data: unknown) =>
    apiClient.post<ApiResponse<StudioContentItem>>('/studio/admin/content', data),

  adminUpdateContent: (id: string, data: unknown) =>
    apiClient.put<ApiResponse<StudioContentItem>>(`/studio/admin/content/${id}`, data),

  adminDeleteContent: (id: string) =>
    apiClient.delete(`/studio/admin/content/${id}`),

  adminTogglePublished: (id: string) =>
    apiClient.patch(`/studio/admin/content/${id}/toggle`),
}

// ── Projects ──────────────────────────────────────────────────────────────────

export const projectsApi = {
  list: (params?: { search?: string; page?: number; pageSize?: number }) =>
    apiClient.get<ApiResponse<PagedResult<ProjectSummary>>>('/projects', { params }),

  get: (id: string) =>
    apiClient.get<ApiResponse<Project>>(`/projects/${id}`),

  create: (data: { title: string; description?: string }) =>
    apiClient.post<ApiResponse<Project>>('/projects', data),

  update: (id: string, data: { title: string; description?: string; notes?: string; coverImageUrl?: string }) =>
    apiClient.put<ApiResponse<Project>>(`/projects/${id}`, data),

  delete: (id: string) =>
    apiClient.delete(`/projects/${id}`),

  addImage: (id: string, data: { url: string; sourceUrl?: string; title?: string; description?: string; source: string }) =>
    apiClient.post<ApiResponse<ProjectImage>>(`/projects/${id}/images`, data),

  removeImage: (id: string, imageId: string) =>
    apiClient.delete(`/projects/${id}/images/${imageId}`),

  reorderImages: (id: string, ids: string[]) =>
    apiClient.patch(`/projects/${id}/images/reorder`, { ids }),

  addTrack: (id: string, data: {
    spotifyId: string; type: string; title: string; artist?: string; albumName?: string;
    albumArtUrl?: string; previewUrl?: string; spotifyUri: string; externalUrl?: string; durationMs: number
  }) =>
    apiClient.post<ApiResponse<ProjectTrack>>(`/projects/${id}/tracks`, data),

  removeTrack: (id: string, trackId: string) =>
    apiClient.delete(`/projects/${id}/tracks/${trackId}`),

  reorderTracks: (id: string, ids: string[]) =>
    apiClient.patch(`/projects/${id}/tracks/reorder`, { ids }),
}

// ── Check In / Out ────────────────────────────────────────────────────────────

export const checkInApi = {
  getVisits: (date?: string) =>
    apiClient.get<ApiResponse<VisitListItem[]>>('/admin/check-in/visits', { params: date ? { date } : {} }),

  getVisit: (visitId: string) =>
    apiClient.get<ApiResponse<VisitDetail>>(`/admin/check-in/visits/${visitId}`),

  addWalkIn: (data: { customerName: string; customerEmail?: string; customerPhone?: string; serviceOfferingId: string }) =>
    apiClient.post<ApiResponse<VisitDetail>>('/admin/check-in/visits/walk-in', data),

  confirmAndCheckIn: (visitId: string) =>
    apiClient.post<ApiResponse<VisitDetail>>(`/admin/check-in/visits/${visitId}/confirm-check-in`),

  checkIn: (visitId: string) =>
    apiClient.post<ApiResponse<VisitDetail>>(`/admin/check-in/visits/${visitId}/check-in`),

  undoCheckIn: (visitId: string) =>
    apiClient.post<ApiResponse<VisitDetail>>(`/admin/check-in/visits/${visitId}/undo-check-in`),

  markNoShow: (visitId: string) =>
    apiClient.post<ApiResponse<VisitDetail>>(`/admin/check-in/visits/${visitId}/no-show`),

  undoNoShow: (visitId: string) =>
    apiClient.post<ApiResponse<VisitDetail>>(`/admin/check-in/visits/${visitId}/undo-no-show`),

  saveCheckout: (visitId: string, data: {
    items: { description: string; amountCents: number }[]
    discounts: { description: string; amountCents: number }[]
  }) =>
    apiClient.post<ApiResponse<VisitDetail['checkout']>>(`/admin/check-in/visits/${visitId}/checkout`, data),

  pay: (checkoutId: string, data: {
    method: PaymentMethod
    tipPercent?: number | null
    cardToken?: string
    cashReceivedCents?: number
    otherType?: OtherPaymentType
  }) =>
    apiClient.post<ApiResponse<PaymentAttempt>>(`/admin/check-in/checkouts/${checkoutId}/pay`, data),

  cancelAttempt: (attemptId: string) =>
    apiClient.post<ApiResponse<PaymentAttempt>>(`/admin/check-in/payment-attempts/${attemptId}/cancel`),

  getAttempt: (attemptId: string) =>
    apiClient.get<ApiResponse<PaymentAttempt>>(`/admin/check-in/payment-attempts/${attemptId}`),

  refund: (attemptId: string, data: { amountCents: number; reason?: string }) =>
    apiClient.post<ApiResponse<PaymentAttempt>>(`/admin/check-in/payment-attempts/${attemptId}/refund`, data),

  getPayments: (date?: string) =>
    apiClient.get<ApiResponse<PaymentsRow[]>>('/admin/check-in/payments', { params: date ? { date } : {} }),

  exportPayments: (date?: string) =>
    apiClient.get('/admin/check-in/payments/export', { params: date ? { date } : {}, responseType: 'blob' }),

  getSquareSettings: () =>
    apiClient.get<ApiResponse<SquareCheckInSettings>>('/admin/check-in/square/settings'),

  updateSquareSettings: (data: {
    tapOnPhoneEnabled: boolean
    typedCardEnabled: boolean
    cashEnabled: boolean
    otherEnabled: boolean
    terminalEnabled: boolean
    tipPromptEnabled: boolean
  }) =>
    apiClient.put<ApiResponse<SquareCheckInSettings>>('/admin/check-in/square/settings', data),
}
