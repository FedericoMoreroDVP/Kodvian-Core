import { Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatToolbarModule } from '@angular/material/toolbar';

import { AuthSessionService } from '../core/auth/auth-session.service';
import { CurrentUser } from '../core/auth/auth.models';
import { GlobalSearchService } from '../core/services/global-search.service';

@Component({
  selector: 'app-header',
  standalone: true,
  imports: [MatToolbarModule, MatIconModule, MatButtonModule],
  templateUrl: './header.component.html',
  styleUrl: './header.component.scss'
})
export class HeaderComponent implements OnInit {
  private readonly authSession = inject(AuthSessionService);
  private readonly globalSearch = inject(GlobalSearchService);

  @Input() menuExpanded = false;
  @Output() readonly menuClick = new EventEmitter<void>();
  @Output() readonly logoutClick = new EventEmitter<void>();

  user: CurrentUser | null = null;
  searchQuery = '';
  notificationsOpen = false;
  accountOpen = false;

  ngOnInit(): void {
    this.searchQuery = this.globalSearch.query;
    this.user = this.authSession.user;

    this.authSession.user$.subscribe((user) => {
      this.user = user;
    });
  }

  updateSearch(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.searchQuery = value;
    this.globalSearch.setQuery(value);
  }

  toggleNotifications(): void {
    this.notificationsOpen = !this.notificationsOpen;
    this.accountOpen = false;
  }

  toggleAccount(): void {
    this.accountOpen = !this.accountOpen;
    this.notificationsOpen = false;
  }

  cerrarSesion(): void {
    this.accountOpen = false;
    this.logoutClick.emit();
  }

  get userInitials(): string {
    const source = this.user?.fullName?.trim() || this.user?.email || '';
    const parts = source.split(/\s+/).filter(Boolean);

    if (parts.length >= 2) {
      return `${parts[0][0]}${parts[1][0]}`.toUpperCase();
    }

    return source.slice(0, 2).toUpperCase() || 'KC';
  }

  get userRole(): string {
    return this.user?.roles?.join(' · ') || this.user?.role || 'Usuario';
  }
}
