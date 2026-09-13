import { Component, Input, ViewChild, ElementRef, AfterViewInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { VideoResponse } from '../../models/content.model';

@Component({
  selector: 'app-video-player',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './video-player.component.html',
})
export class VideoPlayerComponent implements AfterViewInit {
  @Input() videoResponse!: VideoResponse;
  @Input() imageModel = 'pexels';
  @Input() videoMode: 'short' | 'full_explainer' = 'short';
  @ViewChild('videoElement') videoElement?: ElementRef<HTMLVideoElement>;

  readonly backendBase = 'http://localhost:5001';
  videoAspectRatio = 9 / 16; // default portrait

  ngAfterViewInit(): void {
    if (this.videoElement?.nativeElement) {
      const video = this.videoElement.nativeElement;
      video.addEventListener('loadedmetadata', () => {
        if (video.videoWidth && video.videoHeight) {
          this.videoAspectRatio = video.videoWidth / video.videoHeight;
        }
      });
    }
  }

  imageSourceLabel(): string {
    if (this.imageModel === 'unsplash') return 'Unsplash + Pexels';
    if (this.imageModel === 'pexels') return 'Pexels Stock Photos';
    if (this.imageModel.startsWith('pollinations')) return 'Pollinations.ai';
    if (this.imageModel.startsWith('gpt-image')) return 'GPT Image';
    if (this.imageModel === 'dall-e-3') return 'DALL-E 3';
    if (this.imageModel === 'dall-e-2') return 'DALL-E 2';
    return this.imageModel;
  }

  videoUrl(): string {
    return `${this.backendBase}${this.videoResponse.video_url}`;
  }

  imageUrl(relativeUrl: string): string {
    return `${this.backendBase}${relativeUrl}`;
  }

  getPortraitVideoStyle(): string {
    // For short videos: adjust width based on actual video aspect ratio
    // If video is wider than expected 9:16, constrain it better
    const maxHeight = 'calc(85vh)';
    const width = `min(100%, calc(${maxHeight} * ${this.videoAspectRatio}))`;
    return `width: ${width}; aspect-ratio: ${this.videoAspectRatio};`;
  }

  onImageError(event: Event): void {
    const img = event.target as HTMLImageElement;
    img.style.display = 'none';
    const parent = img.parentElement;
    if (parent && !parent.querySelector('.placeholder-label')) {
      const label = document.createElement('div');
      label.className = 'placeholder-label absolute inset-0 flex items-center justify-center text-white/20 text-xs';
      label.textContent = 'No preview';
      parent.appendChild(label);
    }
  }

  isLongVideo(): boolean {
    return this.videoMode === 'full_explainer';
  }
}
