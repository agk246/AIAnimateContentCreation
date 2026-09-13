export interface Scene {
  scene_number: number;
  role: string;
  duration: string;
  narration: string;
  visual_description: string;
  stock_search_query: string;
  ai_image_prompt: string;
  scene_display_text?: string;
}

export interface ContentResponse {
  viral_hook: string;
  short_story_explanation: string;
  analogy_description?: string;
  scene_breakdown: Scene[];
  instagram_caption: string;
  youtube_shorts_description: string;
  title_options?: string[];
  pinned_comment_prompt?: string;
  youtube_chapters?: string[];
  hashtags: string[];
  background_music_mood: string;
  thumbnail_text: string;
}

export interface ContentOnlyResponse {
  content: ContentResponse;
  research_used: boolean;
  research_facts_found: number;
  research_sources: string[];
  research_context?: string;
}

export interface RawContentResponse {
  topic: string;
  raw_content: string;
}

export interface ChatTurn {
  role: 'user' | 'assistant';
  content: string;
}

export interface ChatRefineRequest {
  topic:           string;
  currentContent:  string;
  userMessage:     string;
  history:         ChatTurn[];
}

export interface ChatRefineResponse {
  reply: string;
}

// ── Scene outline flow ────────────────────────────────────────────────────────

export interface KeyPoint {
  id:       string;
  text:     string;
  selected: boolean;
}

export interface SceneOutlineItem {
  sceneNumber:  number;
  role:         string;
  description:  string;
}

export interface GenerateOutlineRequest {
  topic:             string;
  content:           string;
  selectedKeyPoints: string[];
  template?:         string;
  sceneCount?:       number;
  targetDurationSecs?: number;
  videoMode?:        'short' | 'full_explainer';
  videoRatio?:       '9:16' | '16:9' | '1:1' | '3:4';
}

export interface GenerateOutlineResponse {
  outline: SceneOutlineItem[];
}

export interface GenerateFromOutlineRequest {
  topic:       string;
  content:     string;
  outline:     SceneOutlineItem[];
  contentTone?: string;
  language?:   string;
  imageModel?: string;
  targetDurationSecs?: number;
  videoMode?:  'short' | 'full_explainer';
  videoRatio?: '9:16' | '16:9' | '1:1' | '3:4';
}

export interface RefineSceneRequest {
  topic:             string;
  role:              string;
  currentNarration:  string;
  userMessage:       string;
}

export interface RefineSceneResponse {
  narration:         string;
  visualDescription: string;
}

export interface ContentRequest {
  topic: string;
  imageModel?: string;
  voice?: string;
  sceneCount?: number;
  contentTone?: string;
  newsVisualStyle?: 'editorial-realistic' | 'studio-explainer';
  language?: string;
  videoMode?: 'short' | 'full_explainer';
  videoRatio?: '9:16' | '16:9' | '1:1' | '3:4';
  targetDurationSecs?: number;
  useResearch?: boolean;
  customResearchContext?: string;
  sourceNewsUrl?: string;
}

export interface NewsItem {
  id: string;
  title: string;
  description: string;
  source: string;
  source_icon: string;
  date: string;
  url: string;
  points: number;
  trending_score?: number;
  is_trending?: boolean;
}

export interface DeepResearchResponse {
  context:     string;
  facts_found: number;
  sources:     string[];
  urls:        Array<{ title: string; url: string; source: string }>;
}

export interface RssFeedItem {
  id:         number;
  name:       string;
  icon:       string;
  url:        string;
  category:   string;
  isActive:   boolean;
  createdAt:  string;
}

export interface FetchNewsResponse {
  articles: NewsItem[];
  topic: string;
  fetched_at: string;
}

export interface NewsLibraryResponse {
  articles: NewsItem[];
  total: number;
}

export interface NewsFact {
  headline: string;
  source: string;
  date: string;
  key_facts: string[];
  impact: string;
}

export interface ValidatedNewsFact extends NewsFact {
  confidence: number;
  warnings: string[];
  news_score?: NewsScore;
}

export interface NewsScore {
  source_reliability: number;
  fact_count: number;
  duplicate_count: number;
  freshness: number;
  final_score: number;
}

export interface DurationOption {
  label: string;
  secs: number;
}

export interface LanguageOption {
  id: string;
  label: string;
  icon: string;
  tts: string;
}

export interface VoiceOption {
  id: string;
  label: string;
  gender: string;
  description: string;
  icon: string;
}

export interface ToneOption {
  id: string;
  label: string;
  icon: string;
  description: string;
}

export interface Preset {
  id: string;
  label: string;
  icon: string;
  description: string;
  imageModel: string;
  voice: string;
  badge: string;
  tone?: string;
  useResearch?: boolean;
}

export interface PrepareFromContentRequest {
  content:          ContentResponse;
  topic:            string;
  voice?:           string;
  language?:        string;
  image_model?:     string;
  video_mode?:      'short' | 'full_explainer';
  video_ratio?:     '9:16' | '16:9' | '1:1' | '3:4';
  content_tone?:    string;
  news_visual_style?: 'editorial-realistic' | 'studio-explainer';
  source_news_url?: string;
}

export interface VideoResponse {
  video_url: string;
  scene_image_urls: string[];
  content: ContentResponse;
}

export interface LatestSessionResponse {
  session_id: string;
  content: ContentResponse;
  scenes: ScenePreview[];
  video_url?: string | null;
  scene_image_urls: string[];
  video_mode?: 'short' | 'full_explainer' | 'instagram_feed' | 'portrait_3x4';
  video_ratio?: '9:16' | '16:9' | '1:1' | '3:4';
  research_context?: string;
  research_sources?: string[];
  research_facts_found?: number;
}

export interface ScenePreview {
  scene_index: number;
  role: string;
  narration: string;
  image_url: string;
  scene_video_url?: string | null;
  has_diagram: boolean;
  is_reference_image?: boolean;
  image_model?: string;
  scene_display_text?: string;
  stock_search_query?: string;
  scene_category?: string;
  visible_object_count?: number;
  abstract_word_count?: number;
  is_searchable?: boolean;
}

export interface SceneAccuracyCheck {
  sceneNumber: number;
  isAccurate: boolean;
  issue: string;
  suggestedFix: string;
}

export interface SceneClaimCheck {
  scene: number;
  claim: string;
  supportedByResearch: boolean;
}

export interface SceneValidationWarning {
  scene_number: number;
  code:         string;
  severity:     string;
  message:      string;
}

export interface PrepareResponse {
  session_id:           string;
  scenes:               ScenePreview[];
  content:              ContentResponse;
  validation_warnings?: SceneValidationWarning[];
  scene_accuracy_checks?: SceneAccuracyCheck[];
  quality_score?: number;
  quality_passed?: boolean;
  pipeline_log?: string[];
  fact_verification_flags?: string[];
  scene_claim_checks?: SceneClaimCheck[];
  research_used:        boolean;
  research_facts_found: number;
  research_sources:     string[];
  research_context?:    string;
}

export interface RegenerateImageResponse {
  image_url: string;
  scene_video_url?: string | null;
}

export interface UrlFetchResult {
  title:       string;
  description: string;
  content:     string;
  source:      string;
  url:         string;
}

export interface ImageAnalysisResult {
  title:                string;
  topic:                string;
  description:          string;
  key_concepts:         string[];
  detailed_explanation: string;
  suggested_tone:       string;
  source:               string | null;
  is_architecture_diagram?: boolean;
  diagram_description?: string;
}

export interface ReferenceImageResponse {
  reference_image_id: string;
  image_url: string;
}

export interface YouTubeStatus {
  connected: boolean;
  channel_name: string;
}

export interface YouTubePlaylist {
  id:            string;
  title:         string;
  video_count:   number;
  thumbnail_url: string;
  privacy:       string;
}

export interface YouTubeUploadRequest {
  session_id:           string;
  title:                string;
  description:          string;
  tags:                 string[];
  privacy:              'public' | 'unlisted' | 'private';
  made_for_kids:        boolean;
  playlist_id?:         string;
  thumbnail_scene_idx?: number;
}

export interface YouTubeUploadResponse {
  video_id:    string;
  video_url:   string;
  playlist_id?: string;
}

export interface InstagramStatus {
  connected: boolean;
  username:  string;
}

export interface FacebookStatus {
  connected:  boolean;
  page_name:  string;
}

export interface FacebookUploadRequest {
  session_id:  string;
  title:       string;
  description: string;
  hashtags:    string[];
}

export interface FacebookUploadResponse {
  video_id:  string;
  permalink: string;
}

export interface InstagramUploadRequest {
  session_id:    string;
  caption:       string;
  hashtags:      string[];
  share_to_feed: boolean;
}

export interface InstagramUploadResponse {
  media_id:  string;
  permalink: string;
}
