import { Component, Inject, OnDestroy, OnInit } from '@angular/core';
import { MAT_DIALOG_DATA } from '@angular/material/dialog';
import { AcceptanceReportStatus, TimesheetProjectService } from '@app/service/api/timesheet-project.service';
import { of, Subject, timer } from 'rxjs';
import { catchError, exhaustMap, map, takeUntil, takeWhile } from 'rxjs/operators';

@Component({
  selector: 'app-export-modal-loading',
  templateUrl: './export-modal-loading.component.html'
})
export class ExportModalLoadingComponent implements OnInit, OnDestroy {
  report: AcceptanceReportStatus;
  private readonly destroyed = new Subject<void>();

  constructor(
    @Inject(MAT_DIALOG_DATA) private readonly dialogData: { exportId: string },
    private readonly timesheets: TimesheetProjectService
  ) {}

  ngOnInit(): void {
    const { exportId } = this.dialogData;
    timer(0, 30_000).pipe(
      exhaustMap(() => this.timesheets.getAcceptanceReportStatus(exportId).pipe(
        map(response => response && response.result),
        catchError(() => of(null))
      )),
      takeWhile(report => !report || (!report.downloadUrl && report.status !== 'Failed'), true),
      takeUntil(this.destroyed)
    ).subscribe(report => {
      this.report = report;
    });
  }

  ngOnDestroy(): void {
    this.destroyed.next();
    this.destroyed.complete();
  }

}
