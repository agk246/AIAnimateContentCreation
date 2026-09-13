import { Component, signal, OnDestroy, OnInit, HostListener } from '@angular/core';
import { Subscription, firstValueFrom } from 'rxjs';
import { FormsModule } from '@angular/forms';
import { CommonModule } from '@angular/common';
import { ContentGenerationService } from '../../services/content-generation.service';
import { SceneOutlineService } from '../../services/scene-outline.service';
import { VideoService } from '../../services/video.service';
import { ResearchService } from '../../services/research.service';
import { NewsService } from '../../services/news.service';
import { YouTubeService } from '../../services/youtube.service';
import { InstagramService } from '../../services/instagram.service';
import { FacebookService } from '../../services/facebook.service';
import {
  ContentResponse, DurationOption, FetchNewsResponse, LanguageOption, NewsItem, Preset,
  PrepareResponse, ScenePreview, VideoResponse, VoiceOption, ToneOption,
  YouTubeStatus, LatestSessionResponse, YouTubePlaylist,
  InstagramStatus, InstagramUploadRequest, InstagramUploadResponse,
  FacebookStatus, FacebookUploadRequest, FacebookUploadResponse,
  ChatTurn, KeyPoint, SceneOutlineItem, DeepResearchResponse
} from '../../models/content.model';
import { ResultComponent } from '../result/result.component';
import { VideoPlayerComponent } from '../video-player/video-player.component';
import { ImageAnalysisResult } from '../../models/content.model';

interface UploadedImage {
  id:        string;
  file:      File;
  preview:   string;
  analyzing: boolean;
  analysis?: ImageAnalysisResult;
  error?:    string;
}

interface ReferenceImageSelection {
    preview: string;
    referenceImageId: string | null;
    file?: File;
  }

const PREPARE_STEPS = [
  { label: 'Google News · HackerNews · Wikipedia · DuckDuckGo', icon: '🔍', duration: 8000  },
  { label: 'Generating script & scene plan',                     icon: '✍️', duration: 25000 },
  { label: 'Generating images & voice in parallel',              icon: '🎨', duration: 90000 },
];

const SCRIPT_STEPS = [
  { label: 'Google News · HackerNews · Wikipedia · DuckDuckGo', icon: '🔍', duration: 8000  },
  { label: 'Generating script & scene plan',                     icon: '✍️', duration: 25000 },
];

const ASSET_STEPS = [
  { label: 'Generating images & voice in parallel', icon: '🎨', duration: 90000 },
];

const ASSEMBLE_STEPS = [
  { label: 'Encoding scene clips with Ken Burns', icon: '🎬', duration: 60000 },
  { label: 'Assembling final video',              icon: '🎞️', duration: 20000 },
];

export const PRESETS: Preset[] = [
  { id: 'ai-news',      label: 'AI News Reel',        icon: '📰', description: 'Real headlines → dramatic cinematic style', imageModel: 'cinematic', voice: 'nova',  badge: 'Live News',    tone: 'news',        useResearch: true  },
  { id: 'studio-3d',    label: 'Studio 3D',           icon: '🎬', description: 'Professional CGI animation characters',     imageModel: 'cinematic', voice: 'fable', badge: '3D Animation', tone: 'eli5',        useResearch: false },
  { id: 'cinematic',    label: 'Cinematic',            icon: '🎥', description: 'Dramatic film photography style',           imageModel: 'cinematic', voice: 'onyx',  badge: 'Film Style',   tone: 'educational', useResearch: false },
  { id: 'ai-education', label: 'AI / .NET Education', icon: '🧠', description: 'Technical concepts made simple',            imageModel: 'cinematic', voice: 'echo',  badge: 'Echo voice',   tone: 'educational', useResearch: true  },
];

export const VOICES: VoiceOption[] = [
  { id: 'echo',    label: 'Echo',    gender: 'Male',   icon: '🎤', description: 'Clear & authoritative' },
  { id: 'alloy',   label: 'Alloy',   gender: 'Female', icon: '🎵', description: 'Neutral & balanced' },
  { id: 'fable',   label: 'Fable',   gender: 'Female', icon: '📖', description: 'Warm & expressive' },
  { id: 'onyx',    label: 'Onyx',    gender: 'Male',   icon: '🔊', description: 'Deep & cinematic' },
  { id: 'nova',    label: 'Nova',    gender: 'Female', icon: '✨', description: 'Bright & energetic' },
  { id: 'shimmer', label: 'Shimmer', gender: 'Female', icon: '💫', description: 'Soft & friendly' },
];

export const LANGUAGES: LanguageOption[] = [
  { id: 'english',              label: 'English',        icon: '🇺🇸', tts: 'SAPI (offline)' },
  { id: 'mixed-english-telugu', label: 'Telugu+English', icon: '🔥', tts: 'Tenglish · viral style' },
  { id: 'telugu',               label: 'Telugu',         icon: '🇮🇳', tts: 'Edge TTS neural' },
  { id: 'hindi',                label: 'Hindi',          icon: '🇮🇳', tts: 'Edge TTS neural' },
  { id: 'tamil',                label: 'Tamil',          icon: '🇮🇳', tts: 'Edge TTS neural' },
];

export const TONES: ToneOption[] = [
  { id: 'news',         label: 'News Reel',     icon: '📰', description: 'Real headlines → why it matters today' },
  { id: 'eli5',         label: 'ELI5',          icon: '🧒', description: "Explain Like I'm 5 — zero jargon" },
  { id: 'feynman',      label: 'Feynman',        icon: '🔬', description: 'First principles → aha moment' },
  { id: 'educational',  label: 'Educational',   icon: '📚', description: 'Clear explanations, step-by-step' },
  { id: 'funny',        label: 'Funny',          icon: '😂', description: 'Humorous, memes & relatable' },
  { id: 'motivational', label: 'Motivational',   icon: '🚀', description: 'Action-driven & uplifting' },
  { id: 'youtube',      label: 'YouTube Script', icon: '🎬', description: 'Viral creator style — question-driven, high retention' },
];

@Component({
  selector: 'app-home',
  standalone: true,
  imports: [FormsModule, CommonModule, ResultComponent, VideoPlayerComponent],
  templateUrl: './home.component.html',
})
export class HomeComponent implements OnInit, OnDestroy {
  topic = '';

  selectedPreset        = signal<Preset>(PRESETS[0]);
  selectedVoice         = signal<string>('echo');
  selectedTone          = signal<string>('eli5');
  selectedSceneCount    = signal<number>(0);
  selectedLanguage      = signal<string>('english');
  selectedVideoMode     = signal<'short' | 'full_explainer'>('full_explainer');
  selectedVideoRatio    = signal<'9:16' | '16:9' | '1:1' | '3:4'>('16:9');
  selectedDurationSecs  = signal<number>(480);
  useResearch           = signal<boolean>(true);

  // Step flags
  isPreparing     = signal(false);
  isAssembling    = signal(false);
  isLoading       = signal(false);
  isLoadingLatest = signal(false);
  error           = signal('');
  showOptions     = signal(true);
  activityLogs    = signal<string[]>([]);

  // Step 1 result → review screen
  prepareResult      = signal<PrepareResponse | null>(null);
  reviewScenes       = signal<ScenePreview[]>([]);
  regeneratingIdx    = signal<number | null>(null);
  uploadingIdx       = signal<number | null>(null);
  brokenImages       = signal<Set<number>>(new Set());
  researchFactsFound = signal(0);
  researchSources    = signal<string[]>([]);
  researchContext    = signal<string>('');
  copiedResearchContext = signal(false);

  // ── Content Only two-step state ───────────────────────────────────────────
  isGeneratingRaw = signal(false);
  rawTopic        = signal<string>('');

  // ── Chat refinement state ─────────────────────────────────────────────────
  chatHistory  = signal<ChatTurn[]>([]);
  chatInput    = '';
  isChatting   = signal(false);

  // ── Outline flow state ────────────────────────────────────────────────────
  keyPoints            = signal<KeyPoint[]>([]);
  isExtractingKeys     = signal(false);
  selectedTemplate     = signal<string>('');
  sceneOutline         = signal<SceneOutlineItem[]>([]);
  isGeneratingOutline  = signal(false);
  outlineApproved      = signal(false);

  // ── Per-scene refine state ────────────────────────────────────────────────
  refineSceneIdx       = signal<number | null>(null);
  refineSceneInput     = '';
  isRefiningScene      = signal(false);

  // ── Pre-assemble popup state ──────────────────────────────────────────────
  showAssemblePopup    = signal(false);
  popupVideoMode       = signal<'short' | 'long'>('short');

  // ── Thumbnail selection ───────────────────────────────────────────────────
  thumbnailSceneIdx    = signal<number | null>(null);

  // ── Text+Image reference format popup ─────────────────────────────────────
  showRefImageFormatPopup = signal(false);
  refImagePopupVideoMode  = signal<'short' | 'long'>('long');

  // ── Cancel / abort state ──────────────────────────────────────────────────
  cancelledNotice          = signal(false);
  private prepareSubscription:  Subscription | null = null;
  private assembleSubscription: Subscription | null = null;
  private isReassembling = false;

  // ── Two-step flow (script review before images) ───────────────────────────
  scriptReviewMode  = signal(false);
  uploadedByUser    = signal<Set<number>>(new Set());
  /** Incremented after GenerateAssets so Angular re-creates img elements, guaranteeing a fresh fetch. */
  imageRenderKey    = signal(0);

  // Ideal scene counts per format
  private readonly SHORT_MAX = 7;
  private readonly LONG_MIN  = 8;
  private readonly SHORT_IDEAL = 5;
  private readonly LONG_IDEAL  = 12;

  get currentSceneCount() { return this.reviewScenes().length; }

  get popupHasConflict(): boolean {
    const n = this.currentSceneCount;
    if (this.popupVideoMode() === 'short') return n > this.SHORT_MAX;
    return n < this.LONG_MIN;
  }

  get popupConflictMessage(): string {
    const n = this.currentSceneCount;
    if (this.popupVideoMode() === 'short')
      return `You have ${n} scenes — Short works best with ${this.SHORT_IDEAL}. Reduce or re-generate?`;
    return `You have ${n} scenes — Long explainer works best with ${this.LONG_IDEAL}+. Re-generate with more scenes?`;
  }

  get reducedSceneIndices(): number[] {
    const scenes  = this.reviewScenes();
    const target  = this.popupVideoMode() === 'short' ? this.SHORT_IDEAL : this.LONG_IDEAL;
    if (scenes.length <= target) return scenes.map(s => s.scene_index);

    const first  = scenes[0].scene_index;
    const last   = scenes[scenes.length - 1].scene_index;
    const middle = scenes.slice(1, -1).map(s => s.scene_index);
    const needed = Math.max(0, target - 2);

    const step   = middle.length / Math.max(1, needed);
    const picked = Array.from({ length: needed }, (_, i) =>
      middle[Math.min(Math.round(i * step), middle.length - 1)]);

    return [first, ...picked, last];
  }
  urlGenerating      = signal<string>('');   // URL currently being fetched/generated

  // ── Multi-image upload state ──────────────────────────────────────────────
  uploadedImages     = signal<UploadedImage[]>([]);
  imageCheckLoading  = signal(false);        // "Check Content" in progress
  showImagePanel     = signal(false);        // analysis result panel visible
  referenceContentText = '';
  referenceImagePrompt = '';
  referenceImageSelection = signal<ReferenceImageSelection | null>(null);
  isGeneratingReferenceImage = signal(false);
  refImageExplainContent     = signal(false);

  // Add-scene panel
  showAddScene    = signal(false);
  newNarration    = '';
  newSceneFile: File | undefined;
  addingScene     = signal(false);

  // News browser (live fetch + persisted cache)
  showNewsBrowser   = signal(false);
  isFetchingNews    = signal(false);
  isClearingNews    = signal(false);
  newsItems         = signal<NewsItem[]>([]);
  selectedNewsIds   = signal<Set<string>>(new Set());
  newsSearchTopic   = 'artificial intelligence';
  newsFetchedAt     = signal('');
  newsCachedCount   = signal(0);   // articles currently in DB cache
  isDeepResearching = signal(false);
  deepResearchData  = signal<{ result: DeepResearchResponse; article: NewsItem } | null>(null);

  // News library (saved to SQLite)
  showLibrary      = signal(false);
  libraryItems     = signal<NewsItem[]>([]);
  librarySearch    = '';
  isSaving         = signal(false);
  saveFeedback     = signal('');

  // Download
  sessionId        = signal<string | null>(null);
  downloading      = signal(false);
  isDownloadingVid = signal(false);
  downloadName     = '';    // custom filename prefix (blank = use topic)

  // YouTube
  youtubeStatus    = signal<YouTubeStatus>({ connected: false, channel_name: '' });
  showYtUpload     = signal(false);
  ytUploading      = signal(false);
  ytResult         = signal<{ video_id: string; video_url: string } | null>(null);
  ytTitle          = '';
  ytDescription    = '';
  ytTags           = '';
  ytPrivacy: 'public' | 'unlisted' | 'private' = 'private';
  youtubePlaylists = signal<YouTubePlaylist[]>([]);
  selectedPlaylistId = '';

  // Instagram
  instagramStatus  = signal<InstagramStatus>({ connected: false, username: '' });
  showIgUpload     = signal(false);
  igUploading      = signal(false);
  igResult         = signal<{ media_id: string; permalink: string } | null>(null);
  igCaption        = '';
  igHashtagText    = '';
  igShareToFeed    = true;

  // Facebook
  facebookStatus   = signal<FacebookStatus>({ connected: false, page_name: '' });
  showFbUpload     = signal(false);
  fbUploading      = signal(false);
  fbResult         = signal<FacebookUploadResponse | null>(null);
  fbTitle          = '';
  fbDescription    = '';
  fbHashtagText    = '';

  // Step 3 result → video player
  videoResult     = signal<VideoResponse | null>(null);
  result          = signal<ContentResponse | null>(null);

  currentStep     = signal(0);
  currentStepSet  = PREPARE_STEPS;
  sceneBuildPreview = signal<string[]>([]);

  readonly presets    = PRESETS;
  readonly voices     = VOICES;
  readonly tones      = TONES;
  readonly languages  = LANGUAGES;
  readonly sceneCounts = [
    { label: 'Auto', value: 0 },
    { label: '5',    value: 5 },
    { label: '7',    value: 7 },
    { label: '10',   value: 10 },
    { label: '12',   value: 12 },
  ];
  readonly durations: DurationOption[] = [
    { label: '1 min', secs: 60  },
    { label: '2 min', secs: 120 },
    { label: '3 min', secs: 180 },
    { label: '4 min', secs: 240 },
    { label: '5 min', secs: 300 },
    { label: '6 min', secs: 360 },
    { label: '8 min', secs: 480 },
    { label: '10 min', secs: 600 },
  ];
  readonly videoRatios = [
    { label: '9:16 Instagram Shorts', value: '9:16' as const },
    { label: '16:9 YouTube Long', value: '16:9' as const },
    { label: '1:1 Instagram Feed', value: '1:1' as const },
    { label: '3:4 Portrait Cards', value: '3:4' as const },
  ];

  private stepTimer: ReturnType<typeof setTimeout> | null = null;
  private stepIndex = 0;
  private sceneBuildTimer: ReturnType<typeof setInterval> | null = null;

  constructor(
    private contentGenSvc: ContentGenerationService,
    private outlineSvc: SceneOutlineService,
    private videoSvc: VideoService,
    private researchSvc: ResearchService,
    private newsSvc: NewsService,
    private youtubeSvc: YouTubeService,
    private instagramSvc: InstagramService,
    private facebookSvc: FacebookService,
  ) {}

  ngOnInit() {
    this.loadPersistedNews();

    this.youtubeSvc.getStatus().subscribe({
      next: s => {
        this.youtubeStatus.set(s);
        if (s.connected) this.loadPlaylists();
      },
      error: () => {}
    });
    this.instagramSvc.getStatus().subscribe({
      next: s => this.instagramStatus.set(s),
      error: () => {}
    });
    this.facebookSvc.getStatus().subscribe({
      next: s => this.facebookStatus.set(s),
      error: () => {}
    });
  }

  loadPlaylists() {
    this.youtubeSvc.getPlaylists().subscribe({
      next: r => this.youtubePlaylists.set(r.playlists),
      error: () => {}
    });
  }

  loadLatestSession() {
    this.addLog('Loading latest session...');
    this.isLoadingLatest.set(true);
    this.error.set('');
    this.stopStepProgress();

    this.videoSvc.getLatestSession().subscribe({
      next: (data: LatestSessionResponse) => {
        this.brokenImages.set(new Set());
        this.sessionId.set(data.session_id);
        this.result.set(data.content);
        this.reviewScenes.set(data.scenes ?? []);
        this.researchFactsFound.set(data.research_facts_found ?? 0);
        this.researchSources.set(data.research_sources ?? []);
        this.researchContext.set(data.research_context ?? '');
        this.prepareResult.set({
          session_id: data.session_id,
          scenes: data.scenes ?? [],
          content: data.content,
          research_used: false,
          research_facts_found: 0,
          research_sources: [],
        });

        if (data.video_url) {
          this.videoResult.set({
            video_url: data.video_url,
            scene_image_urls: data.scene_image_urls ?? [],
            content: data.content,
          });
        } else {
          this.videoResult.set(null);
        }

        this.isPreparing.set(false);
        this.isAssembling.set(false);
        this.currentStep.set(0);
        this.isLoadingLatest.set(false);
        this.addLog(`Latest session loaded: ${data.session_id}`);

        setTimeout(() =>
          document.getElementById('results-anchor')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
        , 50);
      },
      error: (err) => {
        const message = err?.error?.error ?? 'Could not load latest generated session.';
        this.error.set(message);
        this.addLog(`Load latest session failed: ${message}`);
        this.isLoadingLatest.set(false);
      },
    });
  }

  // Listen for the OAuth popup closing and posting back a message
  @HostListener('window:message', ['$event'])
  onPopupMessage(event: MessageEvent) {
    if (event.data?.youtube === 'connected') {
      this.youtubeStatus.set({ connected: true, channel_name: event.data.channel ?? '' });
      this.loadPlaylists();
    } else if (event.data?.youtube === 'error') {
      this.error.set('YouTube connection error: ' + event.data.message);
    } else if (event.data?.instagram === 'connected') {
      this.instagramStatus.set({ connected: true, username: event.data.username ?? '' });
    } else if (event.data?.instagram === 'error') {
      this.error.set('Instagram connection error: ' + event.data.message);
    } else if (event.data?.facebook === 'connected') {
      this.facebookStatus.set({ connected: true, page_name: event.data.pageName ?? '' });
    } else if (event.data?.facebook === 'error') {
      this.error.set('Facebook connection error: ' + event.data.message);
    }
  }

  selectPreset(preset: Preset) {
    this.selectedPreset.set(preset);
    this.selectedVoice.set(preset.voice);
    if (preset.tone)        this.selectedTone.set(preset.tone);
    if (preset.useResearch !== undefined) this.useResearch.set(preset.useResearch);
  }

  setVideoMode(mode: 'short' | 'full_explainer') {
    this.selectedVideoMode.set(mode);

    if (mode === 'short' && this.selectedDurationSecs() > 120) {
      this.selectedDurationSecs.set(60);
      this.selectedVideoRatio.set('9:16');
    }

    if (mode === 'full_explainer' && this.selectedDurationSecs() < 480) {
      this.selectedDurationSecs.set(480);
      this.selectedVideoRatio.set('16:9');
    }
  }

  onReferenceImageSelected(event: Event) {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;

    const preview = URL.createObjectURL(file);
    this.referenceImageSelection.set({
      preview,
      referenceImageId: null,
      file,
    });
  }

  clearReferenceImageSelection() {
    const current = this.referenceImageSelection();
    if (current?.preview?.startsWith('blob:')) {
      URL.revokeObjectURL(current.preview);
    }
    this.referenceImageSelection.set(null);
  }

  getReferenceImageSeedPrompt(): string {
    const explicitPrompt = this.referenceImagePrompt.trim();
    if (explicitPrompt) return explicitPrompt;

    const contentText = this.referenceContentText.trim();
    if (!contentText) return '';

    const normalized = contentText
      .replace(/\s+/g, ' ')
      .replace(/^RESEARCH.*?:\s*/i, '')
      .trim();

    return normalized.slice(0, 600);
  }

  generateReferenceImageFromText() {
    const seedPrompt = this.getReferenceImageSeedPrompt();
    if (!seedPrompt || this.isGeneratingReferenceImage() || this.isPreparing() || this.isAssembling()) return;

    this.isGeneratingReferenceImage.set(true);
    this.error.set('');

    this.videoSvc.generateReferenceImage(seedPrompt).subscribe({
      next: (resp) => {
        this.clearReferenceImageSelection();
        this.referenceImageSelection.set({
          preview: `http://localhost:5001${resp.image_url}`,
          referenceImageId: resp.reference_image_id,
        });
        this.isGeneratingReferenceImage.set(false);
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Could not generate the reference image.');
        this.isGeneratingReferenceImage.set(false);
      },
    });
  }

  getReferenceImageDownloadName(): string {
    const topicSeed = (this.topic.trim() || this.referenceImagePrompt.trim() || 'reference-image')
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '')
      .slice(0, 50);

    const current = this.referenceImageSelection();
    const fileName = current?.file?.name?.trim();
    if (fileName) return fileName;

    return `${topicSeed || 'reference-image'}.png`;
  }

  generateFromTextAndReferenceImage() {
    const reference = this.referenceImageSelection();
    const effectiveTopic = this.topic.trim() || this.referenceContentText.trim().split('\n')[0] || 'Reference image explainer';
    if (!reference || !this.referenceContentText.trim()) return;

    this.topic = effectiveTopic;
    this.addLog('Generating from text + reference image...');
    this.isPreparing.set(true);
    this.error.set('');
    this.prepareResult.set(null);
    this.videoResult.set(null);
    this.result.set(null);
    this.currentStepSet = PREPARE_STEPS.slice(1);
    this.startStepProgress(this.currentStepSet.length);

    const form = new FormData();
    form.append('topic', effectiveTopic);
    form.append('contentText', this.referenceContentText.trim());
    form.append('voice', this.selectedVoice());
    form.append('language', this.selectedLanguage());
    form.append('imageModel', this.selectedPreset().imageModel);
    form.append('contentTone', this.selectedTone());
    form.append('videoMode', this.selectedVideoMode());
    form.append('videoRatio', this.selectedVideoRatio());
    form.append('targetDurationSecs', this.selectedDurationSecs().toString());
    form.append('sceneCount', this.selectedSceneCount().toString());
    form.append('useResearch', this.useResearch() ? 'true' : 'false');
    form.append('explainContent', this.refImageExplainContent() ? 'true' : 'false');

    if (reference.file) {
      form.append('referenceImage', reference.file);
    } else if (reference.referenceImageId) {
      form.append('referenceImageId', reference.referenceImageId);
    }

    this.prepareSubscription = this.videoSvc.prepareFromReferenceImage(form).subscribe({
      next: (resp) => {
        this.handlePrepareSuccess(resp, {
          researchContext: this.referenceContentText.trim(),
        });
      },
      error: (err) => {
        this.stopStepProgress();
        const message = err?.error?.error ?? 'Failed to generate from text and reference image.';
        this.error.set(message);
        this.addLog(`Generate failed: ${message}`);
        this.isPreparing.set(false);
      },
    });
  }

  copyResearchContext() {
    const text = this.researchContext().trim();
    if (!text) return;

    navigator.clipboard.writeText(text);
    this.copiedResearchContext.set(true);
    setTimeout(() => this.copiedResearchContext.set(false), 2000);
  }

  useResearchContextForReferenceFlow() {
    const text = this.researchContext().trim();
    if (!text) return;

    this.referenceContentText = text;
  }

  private handlePrepareSuccess(
    data: PrepareResponse,
    options?: {
      researchFactsFound?: number;
      researchSources?: string[];
      researchContext?: string;
      clearUrlGenerating?: boolean;
    }
  ) {
    this.stopStepProgress();
    this.currentStep.set(this.currentStepSet.length);
    this.prepareResult.set(data);
    this.sessionId.set(data.session_id);
    this.reviewScenes.set([...data.scenes]);
    this.result.set(data.content);
    this.researchFactsFound.set(options?.researchFactsFound ?? data.research_facts_found ?? 0);
    this.researchSources.set(options?.researchSources ?? data.research_sources ?? []);
    this.researchContext.set(options?.researchContext ?? data.research_context ?? '');
    this.sceneBuildPreview.set(data.scenes.map(s => s.role));
    this.isPreparing.set(false);
    this.thumbnailSceneIdx.set(null);
    this.uploadedByUser.set(new Set());
    this.scriptReviewMode.set(false);
    this.brokenImages.set(new Set());
    this.addLog(`Scene plan ready: ${data.scenes.length} scenes (session ${data.session_id})`);
    this.addLog(`Scenes added: ${data.scenes.map(s => s.role).join(' -> ')}`);
    if ((data.pipeline_log?.length ?? 0) > 0) {
      this.addLog(`Pipeline: ${data.pipeline_log!.join(' | ')}`);
    }
    if ((data.fact_verification_flags?.length ?? 0) > 0) {
      this.addLog(`Fact verification flags: ${data.fact_verification_flags!.join(', ')}`);
    }
    if ((data.scene_claim_checks?.length ?? 0) > 0) {
      const unsupported = data.scene_claim_checks!.filter(c => !c.supportedByResearch).map(c => c.scene);
      if (unsupported.length > 0) {
        this.addLog(`Unsupported claims detected in scenes: ${unsupported.join(', ')} (auto-regenerated).`);
      } else {
        this.addLog('Scene claim checks: all scene claims are supported by research.');
      }
    }
    if ((data.validation_warnings?.length ?? 0) > 0) {
      this.addLog(`Validation warnings: ${data.validation_warnings!.map(w => w.code).join(', ')}`);
    }

    if (options?.clearUrlGenerating) {
      this.urlGenerating.set('');
    }

    if (this.selectedVideoMode() === 'full_explainer') {
      setTimeout(() => this.openAssemblePopup(), 150);
      return;
    }

    setTimeout(() =>
      document.getElementById('results-anchor')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
    , 50);
  }

  // ── Content Only — Step 1: generate raw educational prose for review ────────

  generate() {
    if (!this.topic.trim()) return;
    this.addLog(`Fetching raw content for: ${this.topic.trim()}`);
    this.isGeneratingRaw.set(true);
    this.error.set('');
    this.chatHistory.set([]);
    this.rawTopic.set('');
    this.result.set(null);
    this.prepareResult.set(null);
    this.videoResult.set(null);

    this.contentGenSvc.generateRawContent({
      topic:       this.topic,
      contentTone: this.selectedTone(),
      language:    this.selectedLanguage(),
    }).subscribe({
      next: (data) => {
        // Initial content becomes the first assistant turn — chatHistory is now the only source of truth
        this.chatHistory.set([{ role: 'assistant', content: data.raw_content }]);
        this.rawTopic.set(data.topic);
        this.isGeneratingRaw.set(false);
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Something went wrong.');
        this.isGeneratingRaw.set(false);
      },
    });
  }

  // ── Content Only — Step 2: accept → build scene breakdown (delegates to acceptRefinedContent)
  acceptRawContent() { this.acceptRefinedContent(); }

  rejectRawContent() {
    this.chatHistory.set([]);
    this.rawTopic.set('');
    this.chatInput = '';
    this.keyPoints.set([]);
    this.sceneOutline.set([]);
    this.outlineApproved.set(false);
    this.error.set('');
  }

  // ── Step A: Accept chat content → extract key points ─────────────────────

  acceptRefinedContent() {
    const content = this.acceptLatestContent();
    if (!content) return;
    this.isExtractingKeys.set(true);
    this.error.set('');
    this.keyPoints.set([]);
    this.sceneOutline.set([]);
    this.outlineApproved.set(false);

    this.outlineSvc.extractKeyPoints(this.rawTopic() || this.topic, content)
      .subscribe({
        next: (data) => {
          const points = (data as any).key_points ?? (data as any).keyPoints ?? [];
          this.keyPoints.set(
            points.map((text: string, i: number) => ({
              id: `kp_${i}`, text, selected: true
            }))
          );
          this.isExtractingKeys.set(false);
          setTimeout(() =>
            document.getElementById('key-points-panel')
              ?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 80);
        },
        error: (err) => {
          this.error.set(err?.error?.error ?? 'Key point extraction failed.');
          this.isExtractingKeys.set(false);
        },
      });
  }

  toggleKeyPoint(id: string) {
    this.keyPoints.update(pts =>
      pts.map(p => p.id === id ? { ...p, selected: !p.selected } : p)
    );
  }

  // ── Step B: Generate outline from key points + template ───────────────────

  buildOutline() {
    const content  = this.acceptLatestContent();
    const selected = this.keyPoints().filter(p => p.selected).map(p => p.text);
    if (!content) return;
    this.isGeneratingOutline.set(true);
    this.error.set('');

    this.outlineSvc.generateOutline({
      topic:             this.rawTopic() || this.topic,
      content,
      selectedKeyPoints: selected,
      template:          this.selectedTemplate(),
      sceneCount:        this.selectedSceneCount(),
      targetDurationSecs: this.selectedDurationSecs(),
      videoMode:         this.selectedVideoMode(),
      videoRatio:        this.selectedVideoRatio(),
    }).subscribe({
      next: (data) => {
        this.sceneOutline.set(data.outline ?? []);
        this.isGeneratingOutline.set(false);
        setTimeout(() =>
          document.getElementById('outline-panel')
            ?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 80);
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Outline generation failed.');
        this.isGeneratingOutline.set(false);
      },
    });
  }

  moveOutlineScene(index: number, dir: -1 | 1) {
    const arr   = [...this.sceneOutline()];
    const swap  = index + dir;
    if (swap < 0 || swap >= arr.length) return;
    [arr[index], arr[swap]] = [arr[swap], arr[index]];
    this.sceneOutline.set(arr.map((s, i) => ({ ...s, sceneNumber: i + 1 })));
  }

  deleteOutlineScene(index: number) {
    this.sceneOutline.update(arr =>
      arr.filter((_, i) => i !== index)
         .map((s, i) => ({ ...s, sceneNumber: i + 1 }))
    );
  }

  updateOutlineDescription(index: number, value: string) {
    this.sceneOutline.update(arr =>
      arr.map((s, i) => i === index ? { ...s, description: value } : s)
    );
  }

  addOutlineScene() {
    const arr = this.sceneOutline();
    this.sceneOutline.set([
      ...arr,
      { sceneNumber: arr.length + 1, role: 'Concept', description: 'New scene' }
    ]);
  }

  // ── Step C: Generate full scenes from approved outline ────────────────────

  generateFromOutline() {
    const outline = this.sceneOutline();
    const content = this.acceptLatestContent();
    if (!outline.length || !content) return;

    this.isLoading.set(true);
    this.error.set('');
    this.prepareResult.set(null);
    this.videoResult.set(null);
    this.result.set(null);

    // Phase 1: generate exact scenes respecting the approved outline
    this.outlineSvc.generateFromOutline({
      topic:       this.rawTopic() || this.topic,
      content,
      outline,
      contentTone: this.selectedTone(),
      language:    this.selectedLanguage(),
      imageModel:  'cinematic',
      targetDurationSecs: this.selectedDurationSecs(),
      videoMode:   this.selectedVideoMode(),
      videoRatio:  this.selectedVideoRatio(),
    }).subscribe({
      next: (data) => {
        // Phase 2: create a session with placeholder images — no second LLM call
        this.videoSvc.prepareFromContent({
          content:     data.content,
          topic:       this.rawTopic() || this.topic,
          voice:       this.selectedVoice(),
          language:    this.selectedLanguage(),
          image_model: 'cinematic',
          video_mode:  this.selectedVideoMode(),
          video_ratio: this.selectedVideoRatio(),
        }).subscribe({
          next: (prep) => {
            this.prepareResult.set(prep);
            this.sessionId.set(prep.session_id);
            this.reviewScenes.set([...prep.scenes]);
            this.result.set(prep.content);
            this.thumbnailSceneIdx.set(null);
            this.brokenImages.set(new Set());
            this.uploadedByUser.set(new Set());
            this.isLoading.set(false);
            this.scriptReviewMode.set(true);
            this.keyPoints.set([]);
            this.sceneOutline.set([]);
            this.outlineApproved.set(false);
            this.addLog(`Script ready from outline: ${prep.scenes.length} scenes — review and upload images`);
            setTimeout(() =>
              document.getElementById('results-anchor')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
            , 50);
          },
          error: (err) => {
            this.error.set(err?.error?.error ?? 'Session creation failed.');
            this.isLoading.set(false);
          },
        });
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Scene generation failed.');
        this.isLoading.set(false);
      },
    });
  }

  // ── Per-scene refine ──────────────────────────────────────────────────────

  openRefineScene(index: number) {
    this.refineSceneIdx.set(index);
    this.refineSceneInput = '';
  }

  closeRefineScene() {
    this.refineSceneIdx.set(null);
    this.refineSceneInput = '';
  }

  submitRefineScene() {
    const idx = this.refineSceneIdx();
    const msg = this.refineSceneInput.trim();
    const scenes = this.result()?.scene_breakdown;
    if (idx === null || !msg || !scenes) return;

    const scene = scenes[idx];
    this.isRefiningScene.set(true);
    this.error.set('');

    this.outlineSvc.refineScene({
      topic:            this.rawTopic() || this.topic,
      role:             scene.role,
      currentNarration: scene.narration,
      userMessage:      msg,
    }).subscribe({
      next: (data) => {
        this.result.update(r => {
          if (!r) return r;
          const updated = [...r.scene_breakdown];
          updated[idx] = {
            ...updated[idx],
            narration:          data.narration,
            visual_description: data.visualDescription || updated[idx].visual_description,
          };
          return { ...r, scene_breakdown: updated };
        });
        this.isRefiningScene.set(false);
        this.closeRefineScene();
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Scene refinement failed.');
        this.isRefiningScene.set(false);
      },
    });
  }

  // ── Chat refinement ───────────────────────────────────────────────────────

  sendChatMessage() {
    const msg = this.chatInput.trim();
    if (!msg || this.isChatting()) return;

    const history   = this.chatHistory();
    const lastReply = [...history].reverse().find(t => t.role === 'assistant')?.content ?? '';

    const updatedHistory: ChatTurn[] = [...history, { role: 'user', content: msg }];
    this.chatHistory.set(updatedHistory);
    this.chatInput = '';
    this.isChatting.set(true);
    this.error.set('');

    this.contentGenSvc.chatRefineContent({
      topic:          this.rawTopic() || this.topic,
      currentContent: lastReply,
      userMessage:    msg,
      history:        history,
    }).subscribe({
      next: (data) => {
        this.chatHistory.update(h => [...h, { role: 'assistant', content: data.reply }]);
        this.isChatting.set(false);
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Chat failed.');
        this.isChatting.set(false);
      },
    });
  }

  acceptLatestContent(): string {
    return [...this.chatHistory()].reverse()
      .find(t => t.role === 'assistant')?.content ?? '';
  }

  // ── Step 1: Prepare ────────────────────────────────────────────────────────

  prepareVideo() {
    if (!this.topic.trim()) return;
    this.isPreparing.set(true);
    this.error.set('');
    this.prepareResult.set(null);
    this.videoResult.set(null);
    this.result.set(null);
    this.currentStepSet = this.useResearch() ? PREPARE_STEPS : PREPARE_STEPS.slice(1);
    this.startStepProgress(this.currentStepSet.length);

    this.prepareSubscription = this.videoSvc.prepareVideo({
      topic:              this.topic,
      imageModel:         this.selectedPreset().imageModel,
      voice:              this.selectedVoice(),
      sceneCount:         this.selectedSceneCount(),
      contentTone:        this.selectedTone(),
      language:           this.selectedLanguage(),
      videoMode:          this.selectedVideoMode(),
      videoRatio:         this.selectedVideoRatio(),
      targetDurationSecs: this.selectedDurationSecs(),
      useResearch:        this.useResearch(),
    }).subscribe({
      next: (data) => {
        this.handlePrepareSuccess(data);
      },
      error: (err) => {
        this.stopStepProgress();
        this.error.set(err?.error?.error ?? 'Preparation failed. Please try again.');
        this.isPreparing.set(false);
      },
    });
  }

  // ── Step 2: Regenerate one scene image ────────────────────────────────────

  regenerateScene(sceneIndex: number) {
    const pr = this.prepareResult();
    if (!pr || this.regeneratingIdx() !== null) return;
    this.regeneratingIdx.set(sceneIndex);

    this.videoSvc.regenerateImage(pr.session_id, sceneIndex).subscribe({
      next: (res) => {
        this.brokenImages.update(s => { const n = new Set(s); n.delete(sceneIndex); return n; });
        this.reviewScenes.update(scenes =>
          scenes.map(s => s.scene_index === sceneIndex
            ? {
                ...s,
                image_url: res.image_url,
                scene_video_url: res.scene_video_url ?? null,
                image_model: res.scene_video_url
                  ? 'user-upload-video'
                  : (s.image_model === 'placeholder' ? 'auto-generated' : s.image_model),
              }
            : s)
        );
        this.regeneratingIdx.set(null);
      },
      error: () => { this.regeneratingIdx.set(null); },
    });
  }

  // ── Upload custom image for a scene ──────────────────────────────────────

  onFileSelected(event: Event, sceneIndex: number) {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) return;
    const sid = this.sessionId();
    if (!sid || this.uploadingIdx() !== null) return;
    this.uploadingIdx.set(sceneIndex);

    this.videoSvc.uploadImage(sid, sceneIndex, file).subscribe({
      next: (res) => {
        this.reviewScenes.update(scenes =>
          scenes.map(s => s.scene_index === sceneIndex
            ? {
                ...s,
                image_url: res.image_url,
                scene_video_url: res.scene_video_url ?? null,
                image_model: res.scene_video_url ? 'user-upload-video' : 'user-upload',
              }
            : s));
        this.uploadedByUser.update(set => new Set([...set, sceneIndex]));
        this.uploadingIdx.set(null);
      },
      error: () => this.uploadingIdx.set(null),
    });
  }

  // ── Add a new custom scene ────────────────────────────────────────────────

  onAddSceneFile(event: Event) {
    this.newSceneFile = (event.target as HTMLInputElement).files?.[0];
  }

  addScene() {
    const sid = this.sessionId();
    if (!sid || !this.newNarration.trim() || this.addingScene()) return;
    this.addingScene.set(true);

    this.videoSvc.addScene(sid, this.newNarration, this.newSceneFile).subscribe({
      next: (scene) => {
        this.reviewScenes.update(scenes => [...scenes, scene]);
        this.newNarration = '';
        this.newSceneFile = undefined;
        this.showAddScene.set(false);
        this.addingScene.set(false);
      },
      error: () => this.addingScene.set(false),
    });
  }

  // ── Download all scene images ─────────────────────────────────────────────

  downloadImages() {
    const sid = this.sessionId();
    if (!sid || this.downloading()) return;
    this.downloading.set(true);

    this.videoSvc.downloadImages(sid).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a   = document.createElement('a');
        a.href     = url;
        a.download = `scenes_${sid}.zip`;
        a.click();
        URL.revokeObjectURL(url);
        this.downloading.set(false);
      },
      error: () => this.downloading.set(false),
    });
  }

  // ── Pre-assemble popup actions ────────────────────────────────────────────

  openAssemblePopup() {
    if (this.isAssembling() || !this.prepareResult()) return;
    // Default popup to match the current videoMode setting
    this.popupVideoMode.set(this.selectedVideoMode() === 'full_explainer' ? 'long' : 'short');
    this.showAssemblePopup.set(true);
  }

  closeAssemblePopup() {
    this.showAssemblePopup.set(false);
  }

  confirmAssemble() {
    this.showAssemblePopup.set(false);
    const indices = this.reviewScenes().map(s => s.scene_index);
    this.assembleVideo(indices);
  }

  deleteScene(sceneIndex: number) {
    this.reviewScenes.update(scenes => scenes.filter(s => s.scene_index !== sceneIndex));
    if (this.thumbnailSceneIdx() === sceneIndex) this.thumbnailSceneIdx.set(null);
  }

  reduceAndAssemble() {
    const indices = this.reducedSceneIndices;
    // Update the scene preview list so the user sees which scenes survived
    this.reviewScenes.update(scenes =>
      scenes.filter(s => indices.includes(s.scene_index)));
    this.showAssemblePopup.set(false);
    this.assembleVideo(indices);
  }

  regenerateForFormat() {
    this.showAssemblePopup.set(false);
    const targetCount = this.popupVideoMode() === 'short' ? this.SHORT_IDEAL : this.LONG_IDEAL;
    this.selectedSceneCount.set(targetCount);
    this.selectedVideoMode.set(this.popupVideoMode() === 'short' ? 'short' : 'full_explainer');
    this.prepareVideo();
  }

  // ── Thumbnail selection ───────────────────────────────────────────────────

  setThumbnail(idx: number) {
    this.thumbnailSceneIdx.set(this.thumbnailSceneIdx() === idx ? null : idx);
  }

  get thumbnailUrl(): string | null {
    const idx = this.thumbnailSceneIdx();
    if (idx === null) return null;
    const scene = this.reviewScenes().find(s => s.scene_index === idx);
    return scene ? 'http://localhost:5001' + scene.image_url : null;
  }

  sceneImageUrl(scene: ScenePreview): string {
    return 'http://localhost:5001' + scene.image_url;
  }

  sceneVideoUrl(scene: ScenePreview): string | null {
    if (scene.scene_video_url) {
      return 'http://localhost:5001' + scene.scene_video_url;
    }
    // Backward-compat: older backend responses may omit scene_video_url
    // even when a scene was generated as a video asset.
    const sid = this.sessionId();
    if (sid && (scene.image_model ?? '').toLowerCase().includes('video')) {
      return `http://localhost:5001/generated/${sid}/images/scene_${scene.scene_index + 1}.mp4`;
    }
    return null;
  }

  isSceneVideo(scene: ScenePreview): boolean {
    return this.sceneVideoUrl(scene) !== null;
  }

  get hasPlaceholderImages(): boolean {
    return this.reviewScenes().some(s => s.image_model === 'placeholder');
  }

  confirmAndPrepare() {
    if (!this.topic.trim()) return;
    this.prepareVideo();
  }

  // ── Two-step flow: generate images + audio for script-only sessions ────────

  proceedToGenerateAssets() {
    const pr = this.prepareResult();
    if (!pr) return;
    this.isPreparing.set(true);
    this.error.set('');
    this.currentStepSet = ASSET_STEPS;
    this.startStepProgress(ASSET_STEPS.length);

    this.prepareSubscription = this.videoSvc.generateAssets(pr.session_id).subscribe({
      next: (data) => {
        this.stopStepProgress();
        this.scriptReviewMode.set(false);
        this.brokenImages.set(new Set());
        // Increment render key — forces Angular to re-create img elements from scratch
        this.imageRenderKey.update(k => k + 1);
        // Attach client-side cache-buster so the browser fetches the new AI image, not the cached placeholder
        const ts = Date.now();
        this.reviewScenes.set(data.scenes.map(s => ({
          ...s,
          image_url: s.image_url.split('?')[0] + `?v=${ts}`,
        })));
        this.isPreparing.set(false);
        this.addLog(`Images ready: ${data.scenes.length} scenes`);
        if (this.selectedVideoMode() === 'full_explainer') {
          setTimeout(() => this.openAssemblePopup(), 150);
        } else {
          setTimeout(() =>
            document.getElementById('results-anchor')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
          , 50);
        }
      },
      error: (err) => {
        this.stopStepProgress();
        this.error.set(err?.error?.error ?? 'Image generation failed. Please try again.');
        this.isPreparing.set(false);
      },
    });
  }

  // ── Text+Image reference format popup ─────────────────────────────────────

  openRefImageFormatPopup() {
    if (!this.referenceContentText.trim() || !this.referenceImageSelection()) return;
    this.showRefImageFormatPopup.set(true);
  }

  confirmRefImageGenerate() {
    this.showRefImageFormatPopup.set(false);
    this.selectedVideoMode.set(this.refImagePopupVideoMode() === 'short' ? 'short' : 'full_explainer');
    this.generateFromTextAndReferenceImage();
  }

  // ── Cancel in-progress operations ─────────────────────────────────────────

  cancelPreparation() {
    this.prepareSubscription?.unsubscribe();
    this.prepareSubscription = null;
    this.isPreparing.set(false);
    this.stopStepProgress();
    this.error.set('');
    this.cancelledNotice.set(true);
    setTimeout(() => this.cancelledNotice.set(false), 3500);
    this.addLog('Generation cancelled by user.');
  }

  cancelAssembly() {
    this.assembleSubscription?.unsubscribe();
    this.assembleSubscription = null;
    this.isAssembling.set(false);
    this.stopStepProgress();
    this.error.set('');
    this.cancelledNotice.set(true);
    setTimeout(() => this.cancelledNotice.set(false), 3500);
    this.addLog('Assembly cancelled by user.');
  }

  // ── Step 3: Assemble final video ──────────────────────────────────────────

  assembleVideo(keepIndices?: number[]) {
    if (this.isAssembling()) {
      this.addLog('Assemble already in progress. Ignoring duplicate request.');
      return;
    }

    const pr = this.prepareResult();
    if (!pr) return;
    this.addLog(`Assembling video for session ${pr.session_id}...`);
    this.isAssembling.set(true);
    this.error.set('');
    this.currentStepSet = ASSEMBLE_STEPS;
    this.startStepProgress(ASSEMBLE_STEPS.length);

    const force = this.isReassembling;
    this.isReassembling = false;
    this.assembleSubscription = this.videoSvc.assembleVideo(pr.session_id, keepIndices, force).subscribe({
      next: (data) => {
        this.stopStepProgress();
        this.currentStep.set(ASSEMBLE_STEPS.length);
        this.videoResult.set(data);
        this.result.set(data.content);
        this.isAssembling.set(false);
        this.prepareResult.set(null);
        this.addLog('Video assembled successfully.');
      },
      error: (err) => {
        this.stopStepProgress();
        const message = err?.error?.error ?? 'Assembly failed. Please try again.';
        this.error.set(message);
        this.addLog(`Assembly failed: ${message}`);
        this.isAssembling.set(false);
      },
    });
  }

  // ── Video download with file picker ──────────────────────────────────────

  buildVideoFilename(): string {
    const date = new Date().toISOString().slice(0, 10);          // 2026-05-08
    const raw  = (this.downloadName.trim() || this.topic || 'video').slice(0, 60);
    const slug = raw
      .replace(/[^a-zA-Z0-9\s\-_]/g, '')
      .trim()
      .replace(/\s+/g, '-');
    return `${slug}_${date}.mp4`;
  }

  async downloadVideo() {
    const vid = this.videoResult();
    if (!vid || this.isDownloadingVid()) return;

    this.isDownloadingVid.set(true);
    const videoUrl = `http://localhost:5001${vid.video_url}`;
    const filename = this.buildVideoFilename();

    try {
      // File System Access API — native Save As dialog with any folder
      if ('showSaveFilePicker' in window) {
        const handle = await (window as any).showSaveFilePicker({
          suggestedName: filename,
          types: [{ description: 'MP4 Video', accept: { 'video/mp4': ['.mp4'] } }],
        });
        const response = await fetch(videoUrl);
        const blob     = await response.blob();
        const writable = await handle.createWritable();
        await writable.write(blob);
        await writable.close();
      } else {
        this.triggerAnchorDownload(videoUrl, filename);
      }
    } catch {
      // User cancelled dialog or API unsupported — fall back to anchor download
      this.triggerAnchorDownload(videoUrl, filename);
    } finally {
      this.isDownloadingVid.set(false);
    }
  }

  private triggerAnchorDownload(url: string, filename: string) {
    const a = document.createElement('a');
    a.href     = url;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
  }

  // ── News browser ─────────────────────────────────────────────────────────

  /** Silently loads the last-fetched news batch from the DB cache. */
  loadPersistedNews() {
    this.newsSvc.getFetchedNews().subscribe({
      next: (res) => {
        if (res.articles.length > 0) {
          this.newsItems.set(res.articles);
          this.newsFetchedAt.set(res.fetched_at);
          this.newsCachedCount.set(res.articles.length);
          this.showNewsBrowser.set(true);
        }
      },
      error: () => {}, // silent — DB might not have anything yet
    });
  }

  clearFetchedNews() {
    this.isClearingNews.set(true);
    this.newsSvc.clearFetchedNews().subscribe({
      next: () => {
        this.newsItems.set([]);
        this.selectedNewsIds.set(new Set());
        this.deepResearchData.set(null);
        this.newsFetchedAt.set('');
        this.newsCachedCount.set(0);
        this.showNewsBrowser.set(false);
        this.isClearingNews.set(false);
      },
      error: () => this.isClearingNews.set(false),
    });
  }

  fetchNews() {
    this.isFetchingNews.set(true);
    this.newsItems.set([]);
    this.deepResearchData.set(null);

    this.newsSvc.fetchNews(this.newsSearchTopic).subscribe({
      next: (res: FetchNewsResponse) => {
        this.newsItems.set(res.articles);
        this.newsFetchedAt.set(res.fetched_at);
        this.newsCachedCount.set(res.articles.length);
        this.isFetchingNews.set(false);
        this.showNewsBrowser.set(true);
      },
      error: () => this.isFetchingNews.set(false),
    });
  }

  toggleNewsItem(id: string) {
    // Single-select: deselect if already picked, else pick only this one
    this.selectedNewsIds.update(s => s.has(id) ? new Set<string>() : new Set<string>([id]));
    this.deepResearchData.set(null);
  }

  clearNewsSelection() {
    this.selectedNewsIds.set(new Set());
    this.deepResearchData.set(null);
  }

  // ── Deep research on a single selected article ───────────────────────────

  runDeepResearch() {
    const sel = this.selectedNews;
    if (sel.length !== 1 || this.isDeepResearching()) return;
    const article = sel[0];
    this.isDeepResearching.set(true);
    this.deepResearchData.set(null);

    this.researchSvc.deepResearch(article.title).subscribe({
      next: (result) => {
        this.deepResearchData.set({ result, article });
        this.isDeepResearching.set(false);
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Deep research failed. Please try again.');
        this.isDeepResearching.set(false);
      },
    });
  }

  startContentPath() {
    const data = this.deepResearchData();
    if (!data) return;
    this.topic = data.article.title;
    this.deepResearchData.set(null);
    this.showNewsBrowser.set(false);
    this.isGeneratingRaw.set(true);
    this.error.set('');
    this.chatHistory.set([]);
    this.rawTopic.set('');
    this.result.set(null);
    this.prepareResult.set(null);
    this.videoResult.set(null);

    this.contentGenSvc.generateRawContent({
      topic:                data.article.title,
      contentTone:          this.selectedTone(),
      language:             this.selectedLanguage(),
      customResearchContext: data.result.context,
    }).subscribe({
      next: (resp) => {
        this.chatHistory.set([{ role: 'assistant', content: resp.raw_content }]);
        this.rawTopic.set(resp.topic);
        this.isGeneratingRaw.set(false);
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Content generation failed.');
        this.isGeneratingRaw.set(false);
      },
    });
  }

  /** 45-second tech competitive-analysis reel from deep-research data */
  startTechAnalysisPath() {
    const data = this.deepResearchData();
    if (!data) return;
    const { article, result: research } = data;

    this.topic = article.title;
    this.deepResearchData.set(null);
    this.showNewsBrowser.set(false);
    this.isPreparing.set(true);
    this.error.set('');
    this.prepareResult.set(null);
    this.videoResult.set(null);
    this.result.set(null);
    this.uploadedByUser.set(new Set());
    this.selectedVideoMode.set('short');
    this.currentStepSet = SCRIPT_STEPS.slice(1);
    this.startStepProgress(this.currentStepSet.length);

    const urlLines = (research.urls ?? []).length
      ? '\n\nSOURCE BLOGS & LINKS:\n' + research.urls.map(u => `• [${u.source}] ${u.title} — ${u.url}`).join('\n')
      : '';

    const techContext = [
      'TECH COMPETITIVE ANALYSIS BRIEF:',
      `• Topic: ${article.title}`,
      `• Source: ${article.source} · ${article.date}`,
      ...(article.url ? [`• Article URL: ${article.url}`] : []),
      '',
      'RESEARCH FINDINGS:',
      research.context,
      urlLines,
      '',
      'ANALYSIS FOCUS (follow these exactly):',
      '1. What makes this technology/product unique — its key features and specialties',
      '2. Direct competitors: who they are, how this compares feature-by-feature',
      '3. Market impact: adoption speed, disruption level, business/developer implications',
      '4. Real-world use cases and what practitioners are saying (cite source links above)',
    ].join('\n');

    this.prepareSubscription = this.videoSvc.prepareScript({
      topic:                article.title,
      imageModel:           'cinematic',
      voice:                'nova',
      sceneCount:           5,
      contentTone:          'news',
      language:             this.selectedLanguage(),
      videoMode:            'short',
      videoRatio:           this.selectedVideoRatio(),
      targetDurationSecs:   50,
      useResearch:          false,
      customResearchContext: techContext,
    }).subscribe({
      next: (resp) => {
        this.stopStepProgress();
        this.currentStep.set(this.currentStepSet.length);
        this.prepareResult.set(resp);
        this.sessionId.set(resp.session_id);
        this.reviewScenes.set([...resp.scenes]);
        this.result.set(resp.content);
        this.thumbnailSceneIdx.set(null);
        this.brokenImages.set(new Set());
        this.isPreparing.set(false);
        this.scriptReviewMode.set(true);
        this.addLog(`Tech analysis ready: ${resp.scenes.length} scenes (45-60s)`);
        setTimeout(() =>
          document.getElementById('results-anchor')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
        , 50);
      },
      error: (err) => {
        this.stopStepProgress();
        this.error.set(err?.error?.error ?? 'Tech analysis generation failed.');
        this.addLog(`Tech analysis failed: ${err?.error?.error ?? 'unknown error'}`);
        this.isPreparing.set(false);
      },
    });
  }

  startScenesPath() {
    const data = this.deepResearchData();
    if (!data) return;
    this.topic = data.article.title;
    this.deepResearchData.set(null);
    this.showNewsBrowser.set(false);
    this.isPreparing.set(true);
    this.error.set('');
    this.prepareResult.set(null);
    this.videoResult.set(null);
    this.result.set(null);
    this.uploadedByUser.set(new Set());
    this.currentStepSet = SCRIPT_STEPS.slice(1); // research already done
    this.startStepProgress(this.currentStepSet.length);

    this.prepareSubscription = this.videoSvc.prepareScript({
      topic:                data.article.title,
      imageModel:           'cinematic',
      voice:                this.selectedVoice(),
      sceneCount:           this.selectedSceneCount(),
      contentTone:          'news',
      language:             this.selectedLanguage(),
      videoMode:            this.selectedVideoMode(),
      videoRatio:           this.selectedVideoRatio(),
      targetDurationSecs:   this.selectedDurationSecs(),
      useResearch:          false,
      customResearchContext: data.result.context,
    }).subscribe({
      next: (resp) => {
        this.stopStepProgress();
        this.currentStep.set(this.currentStepSet.length);
        this.prepareResult.set(resp);
        this.sessionId.set(resp.session_id);
        this.reviewScenes.set([...resp.scenes]);
        this.result.set(resp.content);
        this.thumbnailSceneIdx.set(null);
        this.isPreparing.set(false);
        this.scriptReviewMode.set(true);
        this.addLog(`Script ready: ${resp.scenes.length} scenes from deep research`);
        setTimeout(() =>
          document.getElementById('results-anchor')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
        , 50);
      },
      error: (err) => {
        this.stopStepProgress();
        this.error.set(err?.error?.error ?? 'Scene generation failed.');
        this.isPreparing.set(false);
      },
    });
  }

  // ── News library (SQLite) ─────────────────────────────────────────────────

  saveSelectedToLibrary() {
    const sel = this.selectedNews;
    if (!sel.length) return;
    this.isSaving.set(true);
    this.saveFeedback.set('');

    this.newsSvc.saveNewsArticles(sel).subscribe({
      next: (r) => {
        this.isSaving.set(false);
        this.saveFeedback.set(r.saved > 0 ? `✅ ${r.message}` : '⚠️ All articles already in library.');
        setTimeout(() => this.saveFeedback.set(''), 3000);
        if (this.showLibrary()) this.loadLibrary();
      },
      error: () => { this.isSaving.set(false); this.saveFeedback.set('❌ Save failed.'); },
    });
  }

  loadLibrary() {
    this.newsSvc.getNewsLibrary(this.librarySearch).subscribe({
      next: (r) => this.libraryItems.set(r.articles),
      error: () => {},
    });
  }

  openLibrary() {
    this.showLibrary.set(true);
    this.loadLibrary();
  }

  deleteFromLibrary(id: string) {
    this.newsSvc.deleteNewsItem(id).subscribe({
      next: () => this.libraryItems.update(items => items.filter(i => i.id !== id)),
    });
  }

  clearLibrary() {
    if (!confirm('Clear all saved articles?')) return;
    this.newsSvc.clearNewsLibrary().subscribe({
      next: () => this.libraryItems.set([]),
    });
  }

  generateFromLibraryItems(articles: NewsItem[]) {
    if (!articles.length) return;
    this.topic = articles[0].title;
    this.newsSvc.extractFacts(articles).subscribe({
      next: ({ facts }) => {
        this.newsSvc.validateFacts(facts).subscribe({
          next: ({ facts: validated }) => {
            const approved = validated
              .filter(f => f.confidence >= 0.55 && f.key_facts.length > 0)
              .slice(0, 8);

            if (!approved.length) {
              this.error.set('No validated facts available for generation.');
              return;
            }

            const context = [
              'VALIDATED NEWS FACTS:',
              ...approved.flatMap(f => [
                `• [${f.source} · ${f.date}] ${f.headline} (confidence ${Math.round(f.confidence * 100)}%)`,
                ...f.key_facts.map(k => `  - ${k}`),
                `  Impact: ${f.impact}`,
              ]),
            ].join('\n');

            this.showLibrary.set(false);
            this.selectPreset(PRESETS.find(p => p.id === 'ai-news') ?? PRESETS[0]);

            this.isPreparing.set(true);
            this.error.set('');
            this.prepareResult.set(null);
            this.videoResult.set(null);
            this.result.set(null);
            this.currentStepSet = PREPARE_STEPS.slice(1);
            this.startStepProgress(this.currentStepSet.length);

            this.videoSvc.prepareVideo({
              topic:                this.topic,
              imageModel:           'cinematic',
              voice:                'nova',
              sceneCount:           this.selectedSceneCount(),
              contentTone:          'news',
              language:             this.selectedLanguage(),
              videoMode:            this.selectedVideoMode(),
              videoRatio:           this.selectedVideoRatio(),
              targetDurationSecs:   this.selectedDurationSecs(),
              useResearch:          false,
              customResearchContext: context,
            }).subscribe({
              next: (data) => {
                this.handlePrepareSuccess(data, {
                  researchFactsFound: approved.reduce((acc, f) => acc + f.key_facts.length, 0),
                  researchSources: [...new Set(approved.map(f => f.source))],
                  researchContext: context,
                });
              },
              error: (err) => {
                this.stopStepProgress();
                this.error.set(err?.error?.error ?? 'Failed to generate from library.');
                this.isPreparing.set(false);
              },
            });
          },
          error: () => {
            this.error.set('Failed to validate extracted facts.');
          }
        });
      },
      error: () => {
        this.error.set('Failed to extract structured facts from selected news.');
      }
    });
  }

  get selectedNews(): NewsItem[] {
    return this.newsItems().filter(n => this.selectedNewsIds().has(n.id));
  }

  // ── Voice Clone (XTTS-v2) ─────────────────────────────────────────────────

  // ── YouTube ───────────────────────────────────────────────────────────────

  connectYoutube() {
    this.youtubeSvc.getAuthUrl().subscribe({
      next: ({ url }) => window.open(url, 'youtube-auth', 'width=520,height=650'),
      error: (err) => this.error.set(err?.error?.error ?? 'Could not get YouTube auth URL.'),
    });
  }

  disconnectYoutube() {
    this.youtubeSvc.disconnect().subscribe({
      next: () => this.youtubeStatus.set({ connected: false, channel_name: '' }),
    });
  }

  prefillYoutubeForm() {
    // Use assembled video content if available, otherwise fall back to scene plan content
    const content = this.videoResult()?.content ?? this.result();
    if (!content) return;

    this.ytTitle = content.title_options?.[0] || content.viral_hook || content.thumbnail_text || this.topic;

    const base    = content.youtube_shorts_description || '';
    const analogy = content.analogy_description
      ? `\n\n📌 Real-World Analogy:\n${content.analogy_description}`
      : '';

    const chapters = content.youtube_chapters?.length
      ? `\n\nChapters:\n${content.youtube_chapters.join('\n')}`
      : '';
    const pinnedComment = content.pinned_comment_prompt
      ? `\n\nPinned comment:\n${content.pinned_comment_prompt}`
      : '';

    const tags = (content.hashtags || []).map(h => h.startsWith('#') ? h : `#${h}`);
    const hashtagLine = tags.length ? `\n\n${tags.join(' ')}` : '';

    this.ytDescription = base + chapters + analogy + pinnedComment + hashtagLine;
    this.ytTags = tags.map(h => h.replace('#', '')).join(', ');

    this.showYtUpload.set(true);
  }

  sourceIcon(name: string): string {
    const map: Record<string, string> = {
      'Google News': '📰', 'HackerNews': '🦊',
      'DuckDuckGo':  '🦆', 'Wikipedia':  '📖',
    };
    return map[name] ?? '🔗';
  }

  onImgError(idx: number) { this.brokenImages.update(s => new Set([...s, idx])); }

  roleBg(role: string): string {
    const map: Record<string, string> = {
      hook: '#4c1d95', problem: '#7f1d1d', 'real story': '#1e3a5f',
      concept: '#1a3a2a', analogy: '#2d1a4a', mechanics: '#1a2e4a',
      mistakes: '#4a1a1a', examples: '#1a3a2a', takeaways: '#1a2a4a',
      'next step': '#1a3a3a', cta: '#2a1a4a',
    };
    return map[role.toLowerCase()] ?? '#1e1b4b';
  }

  setYtPrivacy(p: string) {
    this.ytPrivacy = p as 'public' | 'unlisted' | 'private';
  }

  /** Extract the first http(s) URL from a research item string, or null if none */
  extractUrl(item: string): string | null {
    const m = item.match(/https?:\/\/[^\s]+/);
    return m ? m[0].replace(/[.,;)'"]+$/, '') : null;
  }

  /** Build a display-ready research context string from manually selected news articles */
  private buildNewsResearchContext(articles: NewsItem[]): string {
    const lines = ['LATEST NEWS & TRENDS:'];
    for (const a of articles) {
      const url  = a.url ? ` — ${a.url}` : '';
      const pts  = a.points > 0 ? ` · ${a.points} pts` : '';
      lines.push(`• [${a.source} · ${a.date}${pts}] ${a.title}${url}`);
      if (a.description) lines.push(`  ${a.description}`);
    }
    if (articles.some(a => a.url)) {
      lines.push('', 'SOURCE URLS (article links):');
      for (const a of articles.filter(a => a.url))
        lines.push(`• ${a.source}: ${a.url}`);
    }
    return lines.join('\n');
  }

  // ── Multi-image upload methods ────────────────────────────────────────────

  onImagesSelected(event: Event) {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = '';
    if (!files.length) return;

    const newImages: UploadedImage[] = files.map(file => ({
      id:        crypto.randomUUID(),
      file,
      preview:   URL.createObjectURL(file),
      analyzing: false,
    }));
    this.uploadedImages.update(imgs => [...imgs, ...newImages]);
    this.showImagePanel.set(false); // reset panel when new images added
  }

  removeImage(id: string) {
    this.uploadedImages.update(imgs => {
      const removed = imgs.find(i => i.id === id);
      if (removed) URL.revokeObjectURL(removed.preview);
      return imgs.filter(i => i.id !== id);
    });
    if (!this.uploadedImages().length) this.showImagePanel.set(false);
  }

  clearAllImages() {
    this.uploadedImages().forEach(i => URL.revokeObjectURL(i.preview));
    this.uploadedImages.set([]);
    this.showImagePanel.set(false);
  }

  /** Check Content — analyze all uploaded images with GPT-4o Vision */
  checkImageContent() {
    const images = this.uploadedImages();
    if (!images.length || this.imageCheckLoading()) return;
    this.imageCheckLoading.set(true);
    this.error.set('');

    // Mark all as analyzing
    this.uploadedImages.update(imgs => imgs.map(i => ({ ...i, analyzing: true, error: undefined })));

    const tasks = images.map(img =>
      firstValueFrom(this.researchSvc.analyzeImage(img.file)).then(
        analysis => ({ id: img.id, analysis, error: undefined }),
        err      => ({ id: img.id, analysis: undefined, error: err?.error?.error ?? 'Analysis failed' })
      )
    );

    Promise.all(tasks).then(results => {
      this.uploadedImages.update(imgs => imgs.map(img => {
        const r = results.find(r => r.id === img.id)!;
        return { ...img, analyzing: false, analysis: r.analysis, error: r.error };
      }));
      this.imageCheckLoading.set(false);
      this.showImagePanel.set(true);
    });
  }

  /** Generate video from all analyzed images combined */
  generateFromImages() {
    const images  = this.uploadedImages();
    const analyzed = images.filter(i => i.analysis);
    if (!analyzed.length) { this.checkImageContent(); return; }

    // Merge all analyses into one rich context
    const allConcepts = [...new Set(analyzed.flatMap(i => i.analysis!.key_concepts))];
    const primaryTopic = analyzed[0].analysis!.topic || analyzed[0].analysis!.title;
    const architectureImages = analyzed.filter(i => i.analysis?.is_architecture_diagram);
    const combinedDiagramDescription = architectureImages
      .map(i => i.analysis?.diagram_description?.trim())
      .filter((v): v is string => !!v)
      .join('\n');

    const ctx = [
      'WHAT IT IS:',
      ...analyzed.map(i => `• ${i.analysis!.description}`),
      '',
      'LATEST NEWS & TRENDS:',
      ...analyzed.map(i => `• [Image] ${i.analysis!.title}`),
      '',
      'KEY DATA:',
      ...allConcepts.map(c => `• ${c}`),
      '',
      'KEY CONCEPTS:',
      ...allConcepts.map((c, i) => `${i + 1}. ${c}`),
      '',
      `IMAGE ARCHITECTURE SIGNAL: ${architectureImages.length > 0 ? 'true' : 'false'}`,
      ...(architectureImages.length > 0 ? [`DIAGRAM DESCRIPTION:\n${combinedDiagramDescription}`, ''] : []),
      '',
      'RELATED FACTS:',
      ...analyzed.map(i => i.analysis!.detailed_explanation),
    ].join('\n');

    const validTones = ['eli5','educational','feynman','news','funny','motivational','youtube'];
    const suggestedTone = analyzed[0].analysis!.suggested_tone;
    if (validTones.includes(suggestedTone)) this.selectedTone.set(suggestedTone);

    this.topic = primaryTopic;
    this.isPreparing.set(true);
    this.prepareResult.set(null);
    this.videoResult.set(null);
    this.result.set(null);
    this.currentStepSet = PREPARE_STEPS.slice(1);
    this.startStepProgress(this.currentStepSet.length);

    this.videoSvc.prepareVideo({
      topic:                this.topic,
      imageModel:           this.selectedPreset().imageModel,
      voice:                this.selectedVoice(),
      sceneCount:           this.selectedSceneCount(),
      contentTone:          this.selectedTone(),
      language:             this.selectedLanguage(),
      videoMode:            this.selectedVideoMode(),
      videoRatio:           this.selectedVideoRatio(),
      targetDurationSecs:   this.selectedDurationSecs(),
      useResearch:          false,
      customResearchContext: ctx,
    }).subscribe({
      next: (resp) => {
        this.handlePrepareSuccess(resp, {
          researchFactsFound: allConcepts.length + analyzed.length,
          researchSources: ['GPT-4o Vision'],
          researchContext: ctx,
        });
      },
      error: (err) => {
        this.stopStepProgress();
        this.error.set(err?.error?.error ?? 'Failed to generate from images.');
        this.isPreparing.set(false);
      },
    });
  }

  /** Scrape a URL, build research context from it, then generate a video */
  generateFromUrl(url: string, titleHint = '') {
    if (this.urlGenerating()) return;
    this.urlGenerating.set(url);
    this.error.set('');

    this.researchSvc.fetchUrlContent(url).subscribe({
      next: (data) => {
        // Use the scraped article as the video topic and research context
        this.topic = data.title || titleHint || url;

        const ctx = [
          'LATEST NEWS & TRENDS:',
          `• [${data.source}] ${data.title} — ${url}`,
          data.description ? `  ${data.description}` : '',
          '',
          data.content,
          '',
          'SOURCE URLS (article links):',
          `• ${data.source}: ${url}`,
        ].filter(l => l !== null).join('\n');

        this.isPreparing.set(true);
        this.prepareResult.set(null);
        this.videoResult.set(null);
        this.result.set(null);
        this.currentStepSet = PREPARE_STEPS.slice(1);
        this.startStepProgress(this.currentStepSet.length);

        this.videoSvc.prepareVideo({
          topic:                this.topic,
          imageModel:           this.selectedPreset().imageModel,
          voice:                this.selectedVoice(),
          sceneCount:           this.selectedSceneCount(),
          contentTone:          this.selectedTone(),
          language:             this.selectedLanguage(),
          videoMode:            this.selectedVideoMode(),
          videoRatio:           this.selectedVideoRatio(),
          targetDurationSecs:   this.selectedDurationSecs(),
          useResearch:          false,
          customResearchContext: ctx,
        }).subscribe({
          next: (resp) => {
            this.handlePrepareSuccess(resp, {
              researchFactsFound: 1,
              researchSources: [data.source],
              researchContext: ctx,
              clearUrlGenerating: true,
            });
          },
          error: (err) => {
            this.stopStepProgress();
            this.error.set(err?.error?.error ?? 'Failed to generate from URL.');
            this.isPreparing.set(false);
            this.urlGenerating.set('');
          },
        });
      },
      error: (err) => {
        this.error.set(err?.error?.error ?? 'Could not fetch the URL. It may require login or block scrapers.');
        this.urlGenerating.set('');
      },
    });
  }

  /** Parse the raw research context string into labelled sections for display */
  researchSections(): { heading: string; icon: string; items: string[] }[] {
    const ctx = this.researchContext();
    if (!ctx) return [];

    const sectionDefs: { heading: string; icon: string; marker: string }[] = [
      { heading: 'AI Blog Updates',      icon: '🤖', marker: 'OFFICIAL AI BLOG UPDATES:' },
      { heading: 'Latest News & Trends', icon: '📰', marker: 'LATEST NEWS & TRENDS:'     },
      { heading: 'What It Is',           icon: '📖', marker: 'WHAT IT IS:'               },
      { heading: 'Key Data',             icon: '📊', marker: 'KEY DATA:'                 },
      { heading: 'Related Facts',        icon: '🔗', marker: 'RELATED FACTS:'            },
      { heading: 'Source URLs',          icon: '🔗', marker: 'SOURCE URLS'               },
    ];

    const result: { heading: string; icon: string; items: string[] }[] = [];

    for (let i = 0; i < sectionDefs.length; i++) {
      const { heading, icon, marker } = sectionDefs[i];
      const start = ctx.indexOf(marker);
      if (start === -1) continue;

      const contentStart = start + marker.length;
      const nextMarkers  = sectionDefs.slice(i + 1).map(s => ctx.indexOf(s.marker)).filter(p => p > start);
      const end          = nextMarkers.length ? Math.min(...nextMarkers) : ctx.length;

      const items = ctx
        .slice(contentStart, end)
        .split('\n')
        .map(l => l.replace(/^•\s*/, '').trim())
        .filter(l => l.length > 0);

      if (items.length > 0) result.push({ heading, icon, items });
    }
    return result;
  }

  uploadToYoutube() {
    const sid = this.sessionId();
    if (!sid || this.ytUploading()) return;

    if (!this.videoResult()) {
      this.error.set('Assemble the video first before posting to YouTube.');
      return;
    }

    this.addLog('Uploading to YouTube...');
    this.ytUploading.set(true);
    this.ytResult.set(null);

    this.youtubeSvc.upload({
      session_id:           sid,
      title:                this.ytTitle,
      description:          this.ytDescription,
      tags:                 this.ytTags.split(',').map(t => t.trim()).filter(Boolean),
      privacy:              this.ytPrivacy,
      made_for_kids:        false,
      playlist_id:          this.selectedPlaylistId || undefined,
      thumbnail_scene_idx:  this.thumbnailSceneIdx() ?? undefined,
    }).subscribe({
      next: (res) => {
        this.ytResult.set(res);
        this.ytUploading.set(false);
        this.showYtUpload.set(false);
        this.chatHistory.set([]);
        this.rawTopic.set('');
        this.addLog(`YouTube upload complete: ${res.video_url}`);
      },
      error: (err) => {
        const message = err?.error?.error ?? 'YouTube upload failed.';
        this.error.set(message);
        this.addLog(`YouTube upload failed: ${message}`);
        this.ytUploading.set(false);
      },
    });
  }

  // ── Instagram ─────────────────────────────────────────────────────────────

  connectInstagram() {
    this.instagramSvc.getAuthUrl().subscribe({
      next: ({ url }) => window.open(url, 'instagram-auth', 'width=520,height=650'),
      error: (err)    => this.error.set(err?.error?.error ?? 'Could not get Instagram auth URL.'),
    });
  }

  disconnectInstagram() {
    this.instagramSvc.disconnect().subscribe({
      next: () => this.instagramStatus.set({ connected: false, username: '' }),
    });
  }

  // Trending platform hashtags appended to every post (topic-agnostic, high-reach)
  private readonly IG_DEFAULT_HASHTAGS = [
    '#reels', '#viral', '#trending', '#fyp', '#explore',
    '#shorts', '#facts', '#knowledge', '#learnontiktok', '#education',
  ];

  prefillInstagramForm() {
    const vid = this.videoResult();
    if (!vid) return;

    // Content-generated hashtags (from AI script)
    const contentTags = (vid.content.hashtags || [])
      .map(h => h.startsWith('#') ? h.toLowerCase() : `#${h.toLowerCase()}`);

    // Merge: content tags first, then fill with defaults not already present
    const defaultsNotDuplicated = this.IG_DEFAULT_HASHTAGS
      .filter(d => !contentTags.includes(d));
    const allHashtags = [...contentTags, ...defaultsNotDuplicated].slice(0, 30);

    // Instagram caption format optimised for silent viewing:
    // - Short punchy hook on line 1 (shows above "...more")
    // - Key points as separate lines (readable without sound)
    // - Blank line separator before hashtags
    const hook    = vid.content.viral_hook || vid.content.thumbnail_text || this.topic;
    const body    = vid.content.youtube_shorts_description || '';
    const keyFacts = (vid.content.scene_breakdown || [])
      .filter((s: any) => s.role === 'Takeaways' || s.role === 'Hook')
      .map((s: any) => `▶ ${s.narration?.split('.')[0]}`)
      .slice(0, 3);

    this.igCaption = [
      hook.toUpperCase(),
      '',
      body,
      ...(keyFacts.length ? ['', ...keyFacts] : []),
      '',
      '👇 Watch with sound for full explanation',
    ].join('\n');
    this.igHashtagText = allHashtags.join(' ');

    this.showIgUpload.set(true);
  }

  instagramHashtagCount(): number {
    return this.parseInstagramHashtags(this.igHashtagText).length;
  }

  instagramPreviewCaption(): string {
    const tags = this.parseInstagramHashtags(this.igHashtagText);
    const caption = this.igCaption.trim();
    return tags.length > 0 ? `${caption}\n\n${tags.join(' ')}` : caption;
  }

  uploadToInstagram() {
    const sid = this.sessionId();
    if (!sid || this.igUploading()) return;
    const hashtags = this.parseInstagramHashtags(this.igHashtagText);
    const caption = this.igCaption.trim();
    if (!caption) {
      this.error.set('Instagram caption is required.');
      return;
    }
    this.addLog('Uploading to Instagram...');

    this.igUploading.set(true);
    this.igResult.set(null);

    const req: InstagramUploadRequest = {
      session_id:    sid,
      caption,
      hashtags,
      share_to_feed: this.igShareToFeed,
    };

    this.instagramSvc.upload(req).subscribe({
      next: (res: InstagramUploadResponse) => {
        this.igResult.set(res);
        this.igUploading.set(false);
        this.showIgUpload.set(false);
        this.chatHistory.set([]);
        this.rawTopic.set('');
        this.addLog(`Instagram upload complete: ${res.permalink}`);
      },
      error: (err) => {
        const message = err?.error?.error ?? 'Instagram upload failed.';
        this.error.set(message);
        this.addLog(`Instagram upload failed: ${message}`);
        this.igUploading.set(false);
      },
    });
  }

  // ── Facebook ───────────────────────────────────────────────────────────────

  connectFacebook() {
    this.facebookSvc.getAuthUrl().subscribe({
      next: ({ url }) => window.open(url, 'facebook-auth', 'width=520,height=650'),
      error: (err)    => this.error.set(err?.error?.error ?? 'Could not get Facebook auth URL.'),
    });
  }

  disconnectFacebook() {
    this.facebookSvc.disconnect().subscribe({
      next: () => this.facebookStatus.set({ connected: false, page_name: '' }),
    });
  }

  prefillFacebookForm() {
    const vid = this.videoResult();
    if (!vid) return;
    this.fbTitle       = vid.content.viral_hook ?? '';
    this.fbDescription = vid.content.youtube_shorts_description ?? vid.content.instagram_caption ?? '';
    this.fbHashtagText = (vid.content.hashtags ?? []).join(' ');
    this.showFbUpload.set(true);
  }

  uploadToFacebook() {
    const sid = this.sessionId();
    if (!sid || this.fbUploading()) return;
    const title = this.fbTitle.trim();
    if (!title) { this.error.set('Please enter a video title.'); return; }

    this.addLog('Uploading to Facebook Page...');
    this.fbUploading.set(true);
    this.fbResult.set(null);

    const req: FacebookUploadRequest = {
      session_id:  sid,
      title,
      description: this.fbDescription.trim(),
      hashtags:    this.parseFacebookHashtags(this.fbHashtagText),
    };

    this.facebookSvc.upload(req).subscribe({
      next: (res: FacebookUploadResponse) => {
        this.fbResult.set(res);
        this.fbUploading.set(false);
        this.showFbUpload.set(false);
        this.addLog(`Facebook upload complete: ${res.permalink}`);
      },
      error: (err) => {
        const message = err?.error?.error ?? 'Facebook upload failed.';
        this.error.set(message);
        this.addLog(`Facebook upload failed: ${message}`);
        this.fbUploading.set(false);
      },
    });
  }

  private parseFacebookHashtags(input: string): string[] {
    return [...new Set(
      input
        .split(/[\s,]+/)
        .map(tag => tag.trim().toLowerCase())
        .filter(Boolean)
        .map(tag => tag.startsWith('#') ? tag : `#${tag}`)
    )].slice(0, 30);
  }

  private parseInstagramHashtags(input: string): string[] {
    return [...new Set(
      input
        .split(/[\s,]+/)
        .map(tag => tag.trim().toLowerCase())
        .filter(Boolean)
        .map(tag => tag.startsWith('#') ? tag : `#${tag}`)
    )].slice(0, 30);
  }

  reopenSceneEditor() {
    const sid     = this.sessionId();
    const scenes  = this.reviewScenes();
    const content = this.result();
    if (!sid || !scenes.length || !content) return;

    // Restore the scene review panel from existing in-memory state.
    // The session file still exists on the server so upload/add-scene/assemble all work.
    this.prepareResult.set({
      session_id:           sid,
      scenes,
      content,
      research_used:        false,
      research_facts_found: this.researchFactsFound(),
      research_sources:     this.researchSources(),
    });
    this.videoResult.set(null);
    this.scriptReviewMode.set(false);
    this.error.set('');
    this.isReassembling = true;

    setTimeout(() =>
      document.getElementById('results-anchor')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
    , 50);
  }

  startOver() {
    this.prepareResult.set(null);
    this.videoResult.set(null);
    this.result.set(null);
    this.chatHistory.set([]);
    this.keyPoints.set([]);
    this.sceneOutline.set([]);
    this.rawTopic.set('');
    this.error.set('');
    this.currentStep.set(0);
    this.activityLogs.set([]);
  }

  private addLog(message: string) {
    const ts = new Date().toLocaleTimeString();
    this.activityLogs.update(logs => [...logs, `[${ts}] ${message}`].slice(-120));
  }

  // ── Step progress timer ───────────────────────────────────────────────────

  private startStepProgress(totalSteps: number) {
    this.stepIndex = 0;
    this.currentStep.set(0);
    this.startSceneBuildPreviewIfNeeded();
    this.advanceStep(totalSteps);
  }

  private advanceStep(totalSteps: number) {
    if (this.stepIndex >= totalSteps) return;
    this.currentStep.set(this.stepIndex + 1);
    const duration = this.currentStepSet[this.stepIndex]?.duration ?? 15000;
    this.stepTimer = setTimeout(() => { this.stepIndex++; this.advanceStep(totalSteps); }, duration);
  }

  private stopStepProgress() {
    if (this.stepTimer) { clearTimeout(this.stepTimer); this.stepTimer = null; }
    if (this.sceneBuildTimer) { clearInterval(this.sceneBuildTimer); this.sceneBuildTimer = null; }
  }

  private startSceneBuildPreviewIfNeeded() {
    if (this.sceneBuildTimer) { clearInterval(this.sceneBuildTimer); this.sceneBuildTimer = null; }
    this.sceneBuildPreview.set([]);

    const isScenePlanFlow = this.currentStepSet.some(s => s.label.toLowerCase().includes('scene plan'));
    if (!isScenePlanFlow) return;

    const plannedRoles = this.estimateSceneRolesForPreview();
    if (!plannedRoles.length) return;

    let idx = 0;
    this.sceneBuildPreview.set([plannedRoles[0]]);
    idx = 1;

    this.sceneBuildTimer = setInterval(() => {
      if (!this.isPreparing() || idx >= plannedRoles.length) {
        if (this.sceneBuildTimer) { clearInterval(this.sceneBuildTimer); this.sceneBuildTimer = null; }
        return;
      }
      this.sceneBuildPreview.update(list => [...list, plannedRoles[idx++]]);
    }, 1800);
  }

  private estimateSceneRolesForPreview(): string[] {
    const tone = this.selectedTone();
    const isNews = tone === 'news';
    const isLong = this.selectedVideoMode() === 'full_explainer';
    const requested = this.selectedSceneCount() > 0
      ? this.selectedSceneCount()
      : (isLong ? 12 : 7);

    const news = ['Hook', 'What Happened', 'Key Facts', 'Why It Matters', 'Potential Impact', 'Concerns / Limitations', 'CTA'];
    const standard = isLong
      ? ['Hook', 'Problem', 'Concept', 'Analogy', 'Mechanics', 'Deep Dive', 'Examples', 'Impact', "What's Next", 'Takeaways', 'Next Step', 'CTA']
      : ['Hook', 'Problem', 'Concept', 'Mechanics', 'Examples', 'Impact', 'CTA'];

    const base = isNews ? news : standard;
    if (requested <= base.length) return base.slice(0, requested);

    const extraPool = isNews
      ? ['Key Facts', 'Potential Impact', 'Why It Matters']
      : ['Concept', 'Mechanics', 'Deep Dive', 'Examples'];
    const result = [...base];
    let i = 0;
    while (result.length < requested - 1) {
      result.splice(result.length - 1, 0, extraPool[i % extraPool.length]);
      i++;
    }
    return result;
  }

  ngOnDestroy() { this.stopStepProgress(); }
}
