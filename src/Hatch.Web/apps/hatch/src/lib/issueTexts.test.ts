import { describe, expect, it } from 'vitest';
import {
  ADD_DESCRIPTION_LABEL,
  NO_DESCRIPTION_LINE,
  descriptionHeading,
  hasDescription,
  hasSpecification,
  specificationHeading,
  textPatch,
} from './issueTexts';

describe('descriptionHeading', () => {
  it('says a person wrote it only for a person', () => {
    expect(descriptionHeading('person')).toBe('Description, written by a person');
  });

  it('says only Description for a key and for nobody', () => {
    expect(descriptionHeading('key')).toBe('Description');
    expect(descriptionHeading(null)).toBe('Description');
    expect(descriptionHeading(undefined)).toBe('Description');
  });
});

describe('specificationHeading', () => {
  it('says Hatch wrote it for a key', () => {
    expect(specificationHeading('key')).toBe('Specification, written by Hatch');
  });

  it('says a person edited it for a person', () => {
    expect(specificationHeading('person')).toBe('Specification, edited by a person');
  });

  it('says only Specification where the writer is unknown', () => {
    expect(specificationHeading(null)).toBe('Specification');
  });
});

describe('hasSpecification', () => {
  it('is false for empty and blank text', () => {
    expect(hasSpecification('')).toBe(false);
    expect(hasSpecification('  \n ')).toBe(false);
    expect(hasSpecification(null)).toBe(false);
    expect(hasSpecification(undefined)).toBe(false);
  });

  it('is true for any text', () => {
    expect(hasSpecification('a line')).toBe(true);
  });
});

describe('textPatch', () => {
  it('sends the Specification alone', () => {
    const patch = textPatch('specification', 'x');
    expect(patch).toEqual({ specification: 'x' });
    expect('description' in patch).toBe(false);
  });

  it('sends the description alone', () => {
    const patch = textPatch('description', 'x');
    expect(patch).toEqual({ description: 'x' });
    expect('specification' in patch).toBe(false);
  });
});

describe('hasDescription', () => {
  it('is false for empty and blank text', () => {
    expect(hasDescription('')).toBe(false);
    expect(hasDescription(' \n\t ')).toBe(false);
    expect(hasDescription(null)).toBe(false);
    expect(hasDescription(undefined)).toBe(false);
  });

  it('is true for any words', () => {
    expect(hasDescription('a line')).toBe(true);
  });
});

describe('the stand-in for a missing description', () => {
  it('names no writer and offers to add one', () => {
    expect(NO_DESCRIPTION_LINE).toBe('No person has written a description.');
    expect(ADD_DESCRIPTION_LABEL).toBe('Add a description');
  });
});
