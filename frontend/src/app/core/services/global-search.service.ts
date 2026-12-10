import { Injectable } from '@angular/core';
import { BehaviorSubject } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class GlobalSearchService {
  private readonly querySubject = new BehaviorSubject('');

  readonly query$ = this.querySubject.asObservable();

  get query(): string {
    return this.querySubject.value;
  }

  setQuery(value: string): void {
    this.querySubject.next(value);
  }
}
