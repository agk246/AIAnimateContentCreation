import { Component, Input, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ContentResponse } from '../../models/content.model';

@Component({
  selector: 'app-result',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './result.component.html',
})
export class ResultComponent {
  @Input() content!: ContentResponse;

  copiedKey = signal('');

  copy(text: string, key: string) {
    navigator.clipboard.writeText(text);
    this.copiedKey.set(key);
    setTimeout(() => this.copiedKey.set(''), 2000);
  }

  copyHashtags() {
    this.copy(this.content.hashtags.join(' '), 'hashtags');
  }
}
