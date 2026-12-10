import { TestBed } from '@angular/core/testing';
import { FormBuilder } from '@angular/forms';
import { MatDialogRef } from '@angular/material/dialog';

import { ProyectoFormDialogComponent } from './proyecto-form-dialog.component';

describe('Formulario de proyecto', () => {
  let dialogRef: jasmine.SpyObj<MatDialogRef<ProyectoFormDialogComponent>>;

  beforeEach(() => {
    dialogRef = jasmine.createSpyObj('dialogRef', ['close']);
    TestBed.configureTestingModule({
      providers: [
        FormBuilder,
        { provide: MatDialogRef, useValue: dialogRef }
      ]
    });
  });

  function createComponent(): ProyectoFormDialogComponent {
    return TestBed.runInInjectionContext(() => new ProyectoFormDialogComponent({
      clientes: [{ id: 'client-1', name: 'Cliente Uno' }],
      responsables: []
    }));
  }

  it('no permite guardar sin cliente ni nombre', () => {
    const component = createComponent();

    component.guardar();

    expect(component.form.invalid).toBeTrue();
    expect(component.intentoGuardar).toBeTrue();
    expect(dialogRef.close).not.toHaveBeenCalled();
  });

  it('rechaza fechas inconsistentes y avances decimales', () => {
    const component = createComponent();
    component.form.patchValue({
      clientId: 'client-1',
      name: 'Proyecto válido',
      startDate: new Date(2026, 1, 20),
      estimatedDeliveryDate: new Date(2026, 1, 10),
      progressPercentage: 12.5
    });

    component.guardar();

    expect(component.form.hasError('invalidEstimatedDeliveryDate')).toBeTrue();
    expect(component.form.controls.progressPercentage.hasError('integer')).toBeTrue();
    expect(dialogRef.close).not.toHaveBeenCalled();
  });

  it('normaliza texto y color sin perder un presupuesto igual a cero', () => {
    const component = createComponent();
    component.form.patchValue({
      clientId: 'client-1',
      name: '  Proyecto Aurora  ',
      description: '  Descripción operativa  ',
      calendarColor: '#abcdef',
      startDate: new Date(2026, 1, 10),
      budget: 0,
      progressPercentage: 25
    });

    component.guardar();

    expect(dialogRef.close).toHaveBeenCalledWith(jasmine.objectContaining({
      clientId: 'client-1',
      name: 'Proyecto Aurora',
      description: 'Descripción operativa',
      calendarColor: '#ABCDEF',
      budget: 0,
      progressPercentage: 25,
      startDate: '2026-02-10'
    }));
  });
});
