import { Component, HostListener, OnInit, inject } from '@angular/core';
import { MatSidenavModule } from '@angular/material/sidenav';
import { Router, RouterOutlet } from '@angular/router';

import { AuthSessionService } from '../core/auth/auth-session.service';
import { HeaderComponent } from './header.component';
import { SidebarComponent } from './sidebar.component';
import { AiQuickLauncherComponent } from './ai-quick-launcher.component';

@Component({
  selector: 'app-main-layout',
  standalone: true,
  imports: [MatSidenavModule, RouterOutlet, HeaderComponent, SidebarComponent, AiQuickLauncherComponent],
  templateUrl: './main-layout.component.html',
  styleUrl: './main-layout.component.scss'
})
export class MainLayoutComponent implements OnInit {
  private readonly authSession = inject(AuthSessionService);
  private readonly router = inject(Router);

  sidenavOpened = true;
  sidenavMode: 'side' | 'over' = 'side';
  isMobile = false;

  ngOnInit(): void {
    this.updateSidenavMode();
  }

  toggleSidebar(): void {
    this.sidenavOpened = !this.sidenavOpened;
  }

  onOpenedChange(opened: boolean): void {
    this.sidenavOpened = opened;
  }

  onSidebarItemSelected(): void {
    if (this.isMobile) {
      this.sidenavOpened = false;
    }
  }

  cerrarSesion(): void {
    this.authSession.logout().subscribe(() => {
      void this.router.navigate(['/login']);
    });
  }

  @HostListener('window:resize')
  onWindowResize(): void {
    this.updateSidenavMode();
  }

  private updateSidenavMode(): void {
    const mobile = window.innerWidth <= 960;

    if (mobile === this.isMobile && this.sidenavMode === (mobile ? 'over' : 'side')) {
      return;
    }

    this.isMobile = mobile;
    this.sidenavMode = mobile ? 'over' : 'side';
    this.sidenavOpened = !mobile;
  }
}
