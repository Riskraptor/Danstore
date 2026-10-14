import type { ElementType } from 'react';
import * as SelectPrimitive from '@radix-ui/react-select';
import { Check, ChevronDown } from 'lucide-react';
import { Select, SelectContent } from './ui/select';
import { cn } from '@/lib/utils';

export interface FieldOption<T extends string> {
  id: T;
  label: string;
  description?: string;
}

interface FieldSelectProps<T extends string> {
  id: string;
  label: string;
  value: T;
  options: FieldOption<T>[];
  onChange: (value: T) => void;
  icon?: ElementType;
  className?: string;
}

/**
 * A labelled dropdown built on Radix Select, so every form gets keyboard
 * navigation, type-ahead, Escape to close and screen-reader semantics (the
 * hand-rolled dropdowns it replaces had none of these). Only the label is
 * inside ItemText, so the closed trigger shows the label alone while the
 * open list can also show a description.
 */
export const FieldSelect = <T extends string>({ id, label, value, options, onChange, icon: Icon, className }: FieldSelectProps<T>) => (
  <div className={className}>
    <label htmlFor={id} className="mb-1.5 block text-xs font-medium text-muted-foreground">
      {label}
    </label>
    <Select value={value} onValueChange={(v) => onChange(v as T)}>
      <SelectPrimitive.Trigger
        id={id}
        className="flex h-9 w-full items-center gap-2 rounded-lg border border-input bg-card px-3 text-left text-sm transition-colors hover:border-primary/50 focus:outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:cursor-not-allowed disabled:opacity-50"
      >
        {Icon && <Icon className="h-3.5 w-3.5 shrink-0 text-primary" aria-hidden="true" />}
        <span className="min-w-0 flex-1 truncate">
          <SelectPrimitive.Value />
        </span>
        <SelectPrimitive.Icon asChild>
          <ChevronDown className="h-3.5 w-3.5 shrink-0 opacity-60" />
        </SelectPrimitive.Icon>
      </SelectPrimitive.Trigger>
      <SelectContent>
        {options.map((option) => (
          <SelectPrimitive.Item
            key={option.id}
            value={option.id}
            className={cn(
              'relative flex w-full cursor-default select-none flex-col rounded-sm py-1.5 pl-8 pr-2 text-sm outline-none',
              'focus:bg-accent focus:text-accent-foreground data-[disabled]:pointer-events-none data-[disabled]:opacity-50',
            )}
          >
            <span className="absolute left-2 top-2 flex h-3.5 w-3.5 items-center justify-center">
              <SelectPrimitive.ItemIndicator>
                <Check className="h-4 w-4" />
              </SelectPrimitive.ItemIndicator>
            </span>
            <SelectPrimitive.ItemText>{option.label}</SelectPrimitive.ItemText>
            {option.description && <span className="text-[11px] opacity-70">{option.description}</span>}
          </SelectPrimitive.Item>
        ))}
      </SelectContent>
    </Select>
  </div>
);

export default FieldSelect;
